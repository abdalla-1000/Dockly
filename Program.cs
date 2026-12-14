using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace EdgeDock
{
    public static class Program
    {
        private const string ReloadEventName = @"Local\Dockly_ConfigReload";
        private const string OpenUiEventName = @"Local\Dockly_OpenUI";
        private const string ExplorerAdvancedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string AppName = "Dockly";
        private static int _stopReloadListener;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string windowTitle);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private sealed class TaskbarCreatedWatcher : System.Windows.Forms.NativeWindow, IDisposable
        {
            private readonly uint _msgId;
            private readonly Action _onTaskbarCreated;

            public TaskbarCreatedWatcher(Action onTaskbarCreated)
            {
                _msgId = RegisterWindowMessage("TaskbarCreated");
                _onTaskbarCreated = onTaskbarCreated;
                CreateHandle(new System.Windows.Forms.CreateParams());
            }

            protected override void WndProc(ref System.Windows.Forms.Message m)
            {
                if (_msgId != 0 && m.Msg == (int)_msgId && _onTaskbarCreated != null)
                {
                    try { _onTaskbarCreated(); } catch { }
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                try { DestroyHandle(); } catch { }
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            string exePath = Assembly.GetExecutingAssembly().Location;

            if (args != null && args.Length >= 3 &&
                (string.Equals(args[0], "--move-to-category", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(args[0], "--shortcut-to-category", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(args[0], "--add-to-category", StringComparison.OrdinalIgnoreCase)))
            {
                string addedName;
                string catName;
                if (string.Equals(args[0], "--move-to-category", StringComparison.OrdinalIgnoreCase))
                {
                    ContextMenuRegistrar.HandleMoveToCategoryCommand(
                        args[1], args[2], ReloadEventName, out addedName, out catName);
                }
                else
                {
                    ContextMenuRegistrar.HandleShortcutToCategoryCommand(
                        args[1], args[2], ReloadEventName, out addedName, out catName);
                }
                return;
            }

            Timeline.DesiredFrameRateProperty.OverrideMetadata(
                typeof(Timeline),
                new FrameworkPropertyMetadata { DefaultValue = 60 });

#if DEBUG
            if (args != null && args.Length >= 2 &&
                string.Equals(args[0], "--screenshot-ui", StringComparison.OrdinalIgnoreCase))
            {
                RunUiScreenshotMode(args[1], exePath);
                return;
            }

            if (args != null && args.Length >= 2 &&
                string.Equals(args[0], "--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                RunScreenshotMode(args[1]);
                return;
            }
#endif

            bool isAutoStart = args != null && Array.Exists(args,
                a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Local\Dockly_SingleInstance_Mutex_v1", out createdNew))
            {
                try
                {
                if (!createdNew)
                {
                    if (!isAutoStart)
                    {
                        try
                        {
                            using (EventWaitHandle openEvt = EventWaitHandle.OpenExisting(OpenUiEventName))
                            {
                                openEvt.Set();
                            }
                        }
                        catch { }
                    }
                    return;
                }

                System.Windows.Forms.Application.EnableVisualStyles();
                System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

                EnsureStartupAndContextMenu(exePath);

                Application app = new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };

                MainWindow dockWindow = new MainWindow();
                ControlCenterWindow controlCenter = null;

                Icon trayIconObj = null;
                System.Windows.Forms.ContextMenuStrip menu = null;
                Font boldFont = null;
                EventWaitHandle reloadEvent = null;
                EventWaitHandle openUiEvent = null;
                Thread reloadThread = null;

                using (System.Windows.Forms.NotifyIcon tray = new System.Windows.Forms.NotifyIcon())
                using (TaskbarCreatedWatcher taskbarWatcher = new TaskbarCreatedWatcher(delegate
                {
                    tray.Visible = false;
                    tray.Visible = true;
                }))
                {
                    try
                    {
                    app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs exArgs)
                    {
                        try { tray.Visible = false; } catch { }
                        try
                        {
                            MessageBox.Show("Dockly encountered an unexpected error:\n\n" +
                                (exArgs.Exception != null ? exArgs.Exception.Message : "Unknown error"),
                                "Dockly", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                        catch { }
                        exArgs.Handled = true;
                        try { app.Shutdown(1); } catch { }
                    };

                    AppDomain.CurrentDomain.UnhandledException += delegate
                    {
                        try { tray.Visible = false; } catch { }
                    };

                    trayIconObj = CreateTrayIcon();
                    tray.Icon = trayIconObj;
                    tray.Text = "Dockly — Pure Liquid Workspace";
                    tray.Visible = true;

                    Action openControlCenter = () =>
                    {
                        if (controlCenter == null)
                        {
                            controlCenter = new ControlCenterWindow(
                                false,
                                "Dockly",
                                () => StartupManager.IsEnabled(AppName),
                                (enabled) => StartupManager.SetEnabled(AppName, exePath, enabled),
                                () => ContextMenuRegistrar.IsEnabled(),
                                (enabled) =>
                                {
                                    if (enabled) ContextMenuRegistrar.Sync(ConfigStore.LoadOrCreate(), exePath);
                                    else ContextMenuRegistrar.Remove();
                                },
                                () =>
                                {
                                    dockWindow.ReloadConfig();
                                    if (ContextMenuRegistrar.IsEnabled())
                                    {
                                        ContextMenuRegistrar.Sync(ConfigStore.LoadOrCreate(), exePath);
                                    }
                                },
                                () =>
                                {
                                    if (!dockWindow.IsDockEnabled) dockWindow.SetDockEnabled(true);
                                    else dockWindow.ShowDockFromTray();
                                },
                                () => dockWindow.IsDockEnabled,
                                (enabled) => dockWindow.SetDockEnabled(enabled));
                            controlCenter.Closed += delegate { controlCenter = null; };
                            controlCenter.Show();
                        }
                        else
                        {
                            if (controlCenter.WindowState == WindowState.Minimized)
                            {
                                controlCenter.WindowState = WindowState.Normal;
                            }
                            controlCenter.Show();
                            controlCenter.Activate();
                        }
                    };

                    dockWindow.OpenManagerRequested += delegate
                    {
                        if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                        {
                            dockWindow.Dispatcher.BeginInvoke(openControlCenter);
                        }
                    };

                    dockWindow.ConfigMutated += delegate
                    {
                        if (ContextMenuRegistrar.IsEnabled())
                        {
                            ContextMenuRegistrar.Sync(ConfigStore.LoadOrCreate(), exePath);
                        }
                        if (controlCenter != null)
                        {
                            controlCenter.RefreshFromDisk();
                        }
                    };

                    tray.DoubleClick += delegate
                    {
                        if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                        {
                            dockWindow.Dispatcher.BeginInvoke(openControlCenter);
                        }
                    };

                    menu = new System.Windows.Forms.ContextMenuStrip();

                    System.Windows.Forms.ToolStripMenuItem openMgrItem = new System.Windows.Forms.ToolStripMenuItem("Open Dock Manager...");
                    boldFont = new Font(menu.Font, System.Drawing.FontStyle.Bold);
                    openMgrItem.Font = boldFont;
                    openMgrItem.Click += delegate
                    {
                        if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                        {
                            dockWindow.Dispatcher.BeginInvoke(openControlCenter);
                        }
                    };
                    menu.Items.Add(openMgrItem);

                    menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

                    System.Windows.Forms.ToolStripMenuItem showItem = new System.Windows.Forms.ToolStripMenuItem("Show Dock");
                    showItem.Click += delegate
                    {
                        try
                        {
                            if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                            {
                                dockWindow.Dispatcher.Invoke(new Action(dockWindow.ShowDockFromTray));
                            }
                        }
                        catch { }
                    };
                    menu.Items.Add(showItem);

                    System.Windows.Forms.ToolStripMenuItem desktopIconsItem = new System.Windows.Forms.ToolStripMenuItem("Show Desktop Icons")
                    {
                        Checked = AreDesktopIconsVisible()
                    };
                    desktopIconsItem.Click += delegate
                    {
                        ToggleDesktopIcons();
                        desktopIconsItem.Checked = AreDesktopIconsVisible();
                    };
                    menu.Items.Add(desktopIconsItem);

                    System.Windows.Forms.ToolStripMenuItem startupItem = new System.Windows.Forms.ToolStripMenuItem("Fast Startup with Windows")
                    {
                        Checked = StartupManager.IsEnabled(AppName),
                        CheckOnClick = true
                    };
                    startupItem.Click += delegate
                    {
                        StartupManager.SetEnabled(AppName, exePath, startupItem.Checked);
                    };
                    menu.Items.Add(startupItem);

                    System.Windows.Forms.ToolStripMenuItem contextMenuItem = new System.Windows.Forms.ToolStripMenuItem("Right-click Dockly Menu")
                    {
                        Checked = ContextMenuRegistrar.IsEnabled(),
                        CheckOnClick = true
                    };
                    contextMenuItem.Click += delegate
                    {
                        if (contextMenuItem.Checked)
                        {
                            ContextMenuRegistrar.Sync(ConfigStore.LoadOrCreate(), exePath);
                        }
                        else
                        {
                            ContextMenuRegistrar.Remove();
                        }
                    };
                    menu.Items.Add(contextMenuItem);

                    System.Windows.Forms.ToolStripMenuItem liveBackdropItem = new System.Windows.Forms.ToolStripMenuItem("Live Backdrop (Auto-Update)")
                    {
                        Checked = true,
                        CheckOnClick = true
                    };
                    liveBackdropItem.Click += delegate
                    {
                        try
                        {
                            if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                            {
                                dockWindow.Dispatcher.Invoke(new Action(delegate
                                {
                                    dockWindow.SetLiveBackdropEnabled(liveBackdropItem.Checked);
                                }));
                            }
                        }
                        catch { }
                    };
                    menu.Items.Add(liveBackdropItem);

                    System.Windows.Forms.ToolStripMenuItem openCfg = new System.Windows.Forms.ToolStripMenuItem("Open App & Config Folder");
                    openCfg.Click += delegate
                    {
                        try
                        {
                            string stateDir = ConfigStore.GetStateDirectory();
                            if (string.IsNullOrEmpty(stateDir)) stateDir = AppDomain.CurrentDomain.BaseDirectory;
                            string rootDir = Path.GetPathRoot(stateDir);
                            if (!string.IsNullOrEmpty(stateDir) &&
                                !string.Equals(stateDir, rootDir, StringComparison.OrdinalIgnoreCase))
                            {
                                stateDir = stateDir.TrimEnd('\\', '/');
                            }
                            using (Process p = Process.Start("explorer.exe", "\"" + stateDir + "\"")) { }
                        }
                        catch { }
                    };
                    menu.Items.Add(openCfg);

                    System.Windows.Forms.ToolStripMenuItem reloadCfg = new System.Windows.Forms.ToolStripMenuItem("Reload Config");
                    reloadCfg.Click += delegate
                    {
                        try
                        {
                            if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                            {
                                dockWindow.Dispatcher.Invoke(new Action(() =>
                                {
                                    dockWindow.ReloadConfig();
                                    if (controlCenter != null) controlCenter.RefreshFromDisk();
                                }));
                            }
                        }
                        catch { }
                    };
                    menu.Items.Add(reloadCfg);

                    menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

                    Interlocked.Exchange(ref _stopReloadListener, 0);
                    reloadEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ReloadEventName);
                    openUiEvent = new EventWaitHandle(false, EventResetMode.AutoReset, OpenUiEventName);

                    System.Windows.Forms.ToolStripMenuItem exitItem = new System.Windows.Forms.ToolStripMenuItem("Exit");
                    exitItem.Click += delegate
                    {
                        Interlocked.Exchange(ref _stopReloadListener, 1);
                        try { if (reloadEvent != null) reloadEvent.Set(); }
                        catch { }
                        try { if (openUiEvent != null) openUiEvent.Set(); }
                        catch { }
                        tray.Visible = false;
                        try
                        {
                            if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                            {
                                dockWindow.Dispatcher.Invoke(new Action(() =>
                                {
                                    if (controlCenter != null)
                                    {
                                        try { controlCenter.Close(); }
                                        catch { }
                                    }
                                    dockWindow.Close();
                                    app.Shutdown();
                                }));
                            }
                        }
                        catch { }
                    };
                    menu.Items.Add(exitItem);

                    menu.Opening += delegate
                    {
                        desktopIconsItem.Checked = AreDesktopIconsVisible();
                        startupItem.Checked = StartupManager.IsEnabled(AppName);
                        contextMenuItem.Checked = ContextMenuRegistrar.IsEnabled();
                    };

                    tray.ContextMenuStrip = menu;

                    reloadThread = new Thread(delegate()
                    {
                        WaitHandle[] handles = new WaitHandle[] { reloadEvent, openUiEvent };
                        while (Volatile.Read(ref _stopReloadListener) == 0)
                        {
                            try
                            {
                                int signaled = WaitHandle.WaitAny(handles);
                                if (Volatile.Read(ref _stopReloadListener) != 0) break;
                                if (dockWindow.Dispatcher.HasShutdownStarted || dockWindow.Dispatcher.HasShutdownFinished) break;
                                if (signaled == 1)
                                {
                                    dockWindow.Dispatcher.BeginInvoke(openControlCenter);
                                    continue;
                                }
                            }
                            catch
                            {
                                break;
                            }
                            if (Volatile.Read(ref _stopReloadListener) != 0) break;

                            try
                            {
                                if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                                {
                                    dockWindow.Dispatcher.BeginInvoke(new Action(() =>
                                    {
                                        dockWindow.ReloadConfig();
                                        if (controlCenter != null) controlCenter.RefreshFromDisk();
                                        TryShowLastAddedBalloon(tray);
                                    }));
                                }
                            }
                            catch { }
                        }
                    });
                    reloadThread.IsBackground = true;
                    reloadThread.Start();

                    if (!dockWindow.Dispatcher.HasShutdownStarted && !dockWindow.Dispatcher.HasShutdownFinished)
                    {
                        dockWindow.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            dockWindow.ShowWelcomePeek();
                            if (!isAutoStart)
                            {
                                openControlCenter();
                            }
                        }));
                    }
                    app.Run();
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _stopReloadListener, 1);
                        try { if (reloadEvent != null) reloadEvent.Set(); } catch { }
                        try { if (openUiEvent != null) openUiEvent.Set(); } catch { }
                        if (reloadThread != null && reloadThread.IsAlive)
                        {
                            try { reloadThread.Join(1000); } catch { }
                        }
                        if (reloadEvent != null)
                        {
                            try { reloadEvent.Dispose(); } catch { }
                        }
                        if (openUiEvent != null)
                        {
                            try { openUiEvent.Dispose(); } catch { }
                        }
                        try { tray.Visible = false; } catch { }
                        try { tray.ContextMenuStrip = null; } catch { }
                        try { tray.Icon = null; } catch { }
                        if (menu != null)
                        {
                            try { menu.Dispose(); } catch { }
                        }
                        if (boldFont != null)
                        {
                            try { boldFont.Dispose(); } catch { }
                        }
                        if (trayIconObj != null)
                        {
                            try { trayIconObj.Dispose(); } catch { }
                        }
                    }
                }
                }
                finally
                {
                    if (createdNew)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        private static IntPtr FindShellDefView()
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero) return defView;
            }

            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                IntPtr defView = FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero)
                {
                    found = defView;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static bool AreDesktopIconsVisible()
        {
            IntPtr defView = FindShellDefView();
            if (defView != IntPtr.Zero)
            {
                IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
                if (listView != IntPtr.Zero)
                {
                    return IsWindowVisible(listView);
                }
            }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ExplorerAdvancedPath, false))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("HideIcons");
                        if (v is int) return ((int)v) == 0;
                    }
                }
            }
            catch { }
            return true;
        }

        private static void ToggleDesktopIcons()
        {
            IntPtr defView = FindShellDefView();
            if (defView != IntPtr.Zero)
            {
                SendMessage(defView, 0x0111, (IntPtr)0x7402, IntPtr.Zero);
            }
        }

#if DEBUG
        private static void RunUiScreenshotMode(string outPath, string exePath)
        {
            Application app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
            ControlCenterWindow win = new ControlCenterWindow(
                false,
                "Dockly",
                () => StartupManager.IsEnabled(AppName),
                (enabled) => StartupManager.SetEnabled(AppName, exePath, enabled),
                () => ContextMenuRegistrar.IsEnabled(),
                (enabled) => { },
                () => { },
                () => { },
                () => true,
                (enabled) => { });
            win.RenderPreviewToPng(outPath, false);
            win.Close();
            app.Shutdown(0);
        }

        private static void RunScreenshotMode(string outPath)
        {
            Application app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
            MainWindow w = new MainWindow();
            w.RenderPreviewToPng(outPath);
            w.Close();
            app.Shutdown(0);
        }
#endif

        private static void EnsureStartupAndContextMenu(string exePath)
        {
            string stateDir = ConfigStore.GetStateDirectory();
            try
            {
                StartupManager.MigrateLegacyRunKey(AppName, exePath);
                string startupMarker = Path.Combine(stateDir, ".startup_initialized");
                if (!File.Exists(startupMarker))
                {
                    if (StartupManager.SetEnabled(AppName, exePath, true))
                    {
                        File.WriteAllText(startupMarker, "1");
                    }
                }
            }
            catch { }

            try
            {
                string ctxMarker = Path.Combine(stateDir, ".context_menu_initialized");
                if (!File.Exists(ctxMarker))
                {
                    ContextMenuRegistrar.Sync(ConfigStore.LoadOrCreate(), exePath);
                    File.WriteAllText(ctxMarker, "1");
                }
                else if (ContextMenuRegistrar.IsEnabled())
                {
                    ContextMenuRegistrar.Sync(ConfigStore.LoadOrCreate(), exePath);
                }
            }
            catch { }
        }

        private static void TryShowLastAddedBalloon(System.Windows.Forms.NotifyIcon tray)
        {
            try
            {
                string configDir = ConfigStore.GetStateDirectory();
                if (string.IsNullOrEmpty(configDir)) return;
                string markerPath = Path.Combine(configDir, ".last_added.txt");
                if (!File.Exists(markerPath)) return;

                string raw = File.ReadAllText(markerPath, Encoding.UTF8);
                File.Delete(markerPath);

                if (string.IsNullOrWhiteSpace(raw)) return;
                int sep = raw.IndexOf('|');
                if (sep <= 0 || sep >= raw.Length - 1) return;
                string name = raw.Substring(0, sep).Trim();
                string cat = raw.Substring(sep + 1).Trim();
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(cat))
                {
                    tray.ShowBalloonTip(2000, "Dockly", "Added '" + name + "' to " + cat, System.Windows.Forms.ToolTipIcon.Info);
                }
            }
            catch { }
        }

        private static Icon CreateTrayIcon()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    Icon assoc = Icon.ExtractAssociatedIcon(exe);
                    if (assoc != null) return assoc;
                }
            }
            catch { }

            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 16, 20, 31)))
                using (GraphicsPath path = RoundedRect(new Rectangle(2, 2, 28, 28), 7))
                {
                    g.FillPath(bg, path);
                    using (Pen border = new Pen(Color.FromArgb(140, 92, 225, 230), 1.5f))
                    {
                        g.DrawPath(border, path);
                    }
                }

                using (SolidBrush pill = new SolidBrush(Color.FromArgb(255, 92, 225, 230)))
                using (GraphicsPath bar = RoundedRect(new Rectangle(20, 7, 5, 18), 2))
                {
                    g.FillPath(pill, bar);
                }

                using (SolidBrush dot = new SolidBrush(Color.FromArgb(200, 167, 139, 250)))
                {
                    g.FillEllipse(dot, 8, 9, 7, 7);
                    g.FillEllipse(dot, 8, 18, 7, 7);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath gp = new GraphicsPath();
            gp.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            gp.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            gp.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            gp.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }
}
