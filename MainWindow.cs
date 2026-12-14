using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EdgeDock
{
    public class MainWindow : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private const int WM_DPICHANGED = 0x02E0;
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int SPI_SETWORKAREA = 0x002F;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;
        private const uint WDA_NONE = 0x00000000;
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int pquns);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

        private DockConfig _config;
        private Grid _rootGrid;
        private Grid _dockContainer;

        private LiquidGlassCapsule _primaryCapsule;
        private ScrollViewer _primaryScroll;
        private HwndSource _hwndSource;
        private StackPanel _primaryItemsPanel;
        private Border _primaryPlusBtn;
        private TextBlock _primaryPlusIcon;
        private Border _floatingPill;
        private TextBlock _floatingPillText;
        private TranslateTransform _floatingPillTransform;

        private Border _hoverBridge;

        private LiquidGlassCapsule _secondaryCapsule;
        private StackPanel _secondaryItemsPanel;
        private ScrollViewer _secondaryScroll;
        private Border _secondaryPlusBtn;
        private TextBlock _secondaryPlusIcon;
        private Border _secFloatingPill;
        private TextBlock _secFloatingPillText;
        private TranslateTransform _secFloatingPillTransform;
        private FileSystemWatcher _dockWatcher;
        private DispatcherTimer _watcherDebounce;

        private readonly List<PrimaryTileRefs> _primaryTiles = new List<PrimaryTileRefs>();
        private readonly List<SecondaryTileRefs> _secondaryTiles = new List<SecondaryTileRefs>();
        private readonly List<TextBlock> _secondaryLabels = new List<TextBlock>();
        private readonly Dictionary<string, BitmapSource> _customIconCache =
            new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        private string _activeCategoryId;
        public event Action OpenManagerRequested;
        public event Action ConfigMutated;
        private string _hoveredPrimaryId;
        private int _hoveredSecondaryIdx = -1;
        private bool _dockEnabled = true;
        private bool _isDockVisible;
        private bool _isAnimatingOut;
        private bool _isModalOpen;
        private int _modalDepth;
        private bool _isContextMenuOpen;
        private volatile bool _isClosed;
        private bool _isLightTheme = true;
        private DateTime? _outsideSince;
        private DispatcherTimer _cursorTimer;

        // 60/120Hz spring physics state (zero DropShadowEffect CPU rasterization)
        private bool _renderLoopHooked;
        private DateTime _lastRenderTime = DateTime.UtcNow;

        private double _dockSlideX = 36.0;
        private double _targetDockSlideX = 36.0;
        private double _dockOpacity = 0.0;
        private double _targetDockOpacity = 0.0;

        private bool _secondaryOpen;
        private double _secSlideX = 18.0;
        private double _targetSecSlideX = 18.0;
        private double _secOpacity = 0.0;
        private double _targetSecOpacity = 0.0;

        private double _waveTime = 0.0;
        private BackdropCaptureResult _lastCapture;
        private double _lastStripW = 280.0;
        private double _lastStripH = 780.0;

        // Default false so the dock is visible in screen recordings (OBS/Xbox Game Bar/Snipping Tool);
        // RefreshLiveBackdropAndTheme() still captures the background once before the dock opens.
        private bool _liveBackdropEnabled = false;
        private LiveScreenStripCapturer _liveCapturer;
        private Thread _captureThread;
        private readonly ManualResetEventSlim _captureGate = new ManualResetEventSlim(false);
        private volatile bool _captureStopRequested;
        private readonly object _liveFrameLock = new object();
        private byte[] _latestStripBytes;
        private int _latestStripPxW;
        private int _latestStripPxH;
        private int _latestStripStride;
        private double _latestStripDipW;
        private double _latestStripDipH;
        private double _latestAvgLum = 0.5;
        private volatile bool _hasNewLiveFrame;
        private int _capXPx;
        private int _capYPx;
        private int _capWPx;
        private int _capHPx;
        private double _capDipW;
        private double _capDipH;

        private double _priBulgeY = 60.0;
        private double _targetPriBulgeY = 60.0;
        private double _priBulgeAmp = 0.0;
        private double _targetPriBulgeAmp = 0.0;

        private double _secBulgeY = 60.0;
        private double _targetSecBulgeY = 60.0;
        private double _secBulgeAmp = 0.0;
        private double _targetSecBulgeAmp = 0.0;

        private double _floatingPillY = 44.0;
        private double _targetFloatingPillY = 44.0;
        private double _floatingPillX = 12.0;
        private double _targetFloatingPillX = 12.0;
        private double _floatingPillOpacity = 0.0;
        private double _targetFloatingPillOpacity = 0.0;

        private ScaleTransform _priDropScale;
        private TranslateTransform _priTranslate;
        private double _priScaleX = 1.0;
        private double _targetPriScaleX = 1.0;
        private double _priScaleY = 1.0;
        private double _targetPriScaleY = 1.0;
        private double _priScaleYVel = 0.0;

        private bool _isDraggingTile;
        private bool _isSwappingTiles;
        private bool _priMouseDown;
        private bool _secMouseDown;
        private PrimaryTileRefs _draggedPrimaryRef;
        private SecondaryTileRefs _draggedSecondaryRef;
        private DispatcherTimer _longPressTimer;

        private double _secFloatingPillY = 44.0;
        private double _targetSecFloatingPillY = 44.0;
        private double _secFloatingPillX = 12.0;
        private double _targetSecFloatingPillX = 12.0;
        private double _secFloatingPillOpacity = 0.0;
        private double _targetSecFloatingPillOpacity = 0.0;

        private class PrimaryTileRefs
        {
            public DockCategory Category;
            public Grid SlotGrid;
            public Border LensHalo;
            public Border TileHitBox;
            public ScaleTransform Scale;
            public RotateTransform FloatRotate;
            public TranslateTransform FloatOffset;
            public Color AccentColor;

            public double FloatPhase;
            public bool IsHovered;
            public double CurrentScale = 1.0;
            public double TargetScale = 1.0;
            public double ScaleVelocity = 0.0;
            public double CurrentOpacity = 1.0;
            public double TargetOpacity = 1.0;
            public double CurrentHaloOpacity = 0.0;
            public double TargetHaloOpacity = 0.0;
            public double CurrentFloatFactor = 1.0;
        }

        private class SecondaryTileRefs
        {
            public int Index;
            public DockItem Item;
            public Border Card;
            public FrameworkElement IconVisual;
            public ScaleTransform IconScale;
            public RotateTransform FloatRotate;
            public TranslateTransform FloatOffset;

            public double FloatPhase;
            public double CurrentScale = 1.0;
            public double TargetScale = 1.0;
            public double ScaleVelocity = 0.0;
            public double CurrentFloatFactor = 1.0;
        }

        public MainWindow()
        {
            _config = ConfigStore.LoadOrCreate();

            Title = "Dockly";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;

            SourceInitialized += delegate
            {
                IntPtr hwnd = GetDockHandle();
                if (hwnd != IntPtr.Zero)
                {
                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
                    _hwndSource = HwndSource.FromHwnd(hwnd);
                    if (_hwndSource != null)
                    {
                        _hwndSource.AddHook(WndProc);
                    }
                    ApplyCaptureAffinity();
                }
            };

            LostMouseCapture += delegate
            {
                if (!_isSwappingTiles) CancelTileDrag();
            };

            Closed += delegate
            {
                _isClosed = true;
                if (_cursorTimer != null)
                {
                    try { _cursorTimer.Stop(); } catch { }
                }
                if (_longPressTimer != null)
                {
                    try { _longPressTimer.Stop(); } catch { }
                }
                StopRenderLoop();
                CancelTileDrag();
                if (_hwndSource != null)
                {
                    try { _hwndSource.RemoveHook(WndProc); } catch { }
                    _hwndSource = null;
                }
                if (_dockWatcher != null)
                {
                    try { _dockWatcher.Dispose(); } catch { }
                    _dockWatcher = null;
                }
                if (_watcherDebounce != null)
                {
                    try { _watcherDebounce.Stop(); } catch { }
                }
                _captureStopRequested = true;
                try { _captureGate.Set(); } catch { }
                bool joined = true;
                if (_captureThread != null)
                {
                    try { joined = _captureThread.Join(1000); } catch { joined = false; }
                    if (joined) _captureThread = null;
                }
                if (joined)
                {
                    if (_liveCapturer != null)
                    {
                        try { _liveCapturer.Dispose(); }
                        catch { }
                        _liveCapturer = null;
                    }
                    try { _captureGate.Dispose(); } catch { }
                }
            };

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    HideDockImmediate();
                }
            };

            BuildUi();
            PositionWindow();
            PopulatePrimaryRail();
            StartDockFolderWatcher();

            Opacity = 0;
            Visibility = Visibility.Hidden;
            _isDockVisible = false;

            _cursorTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _cursorTimer.Tick += OnCursorTimerTick;
            _cursorTimer.Start();
        }

        public bool IsDockEnabled { get { return _dockEnabled; } }

        public void SetDockEnabled(bool enabled)
        {
            _dockEnabled = enabled;
            if (!enabled)
            {
                HideDockImmediate();
            }
            else
            {
                ShowDockFromTray();
            }
        }

        public IntPtr GetDockHandle()
        {
            try { return new WindowInteropHelper(this).Handle; }
            catch { return IntPtr.Zero; }
        }

        private void StartDockFolderWatcher()
        {
            try
            {
                string root = ConfigStore.GetDockRootFolder();
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;

                _watcherDebounce = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(350)
                };
                _watcherDebounce.Tick += delegate
                {
                    _watcherDebounce.Stop();
                    if (_isClosed) return;
                    if (_isDraggingTile || _isModalOpen || _isContextMenuOpen)
                    {
                        _watcherDebounce.Start();
                        return;
                    }
                    ReloadConfig();
                };

                _dockWatcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 32768,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                };
                _dockWatcher.Created += delegate { ScheduleFolderReload(); };
                _dockWatcher.Deleted += delegate { ScheduleFolderReload(); };
                _dockWatcher.Renamed += delegate { ScheduleFolderReload(); };
                _dockWatcher.Changed += delegate(object s, FileSystemEventArgs e)
                {
                    if (e != null && e.Name != null &&
                        e.Name.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    {
                        ScheduleFolderReload();
                    }
                };
                _dockWatcher.Error += delegate { ScheduleFolderReload(); };
                _dockWatcher.EnableRaisingEvents = true;
            }
            catch
            {
            }
        }

        private void ScheduleFolderReload()
        {
            if (_isClosed) return;
            try
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_isClosed) return;
                    if (_watcherDebounce != null)
                    {
                        _watcherDebounce.Stop();
                        _watcherDebounce.Start();
                    }
                }));
            }
            catch
            {
            }
        }

        public void ReloadConfig()
        {
            CancelTileDrag();
            _customIconCache.Clear();
            IconExtractor.ClearCache();
            _config = ConfigStore.LoadOrCreate();
            try
            {
                if (ContextMenuRegistrar.IsEnabled())
                {
                    string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                    if (!string.IsNullOrEmpty(exePath))
                    {
                        ContextMenuRegistrar.Sync(_config, exePath);
                    }
                }
            }
            catch { }
            string prevActive = _activeCategoryId;
            if (_primaryCapsule != null) _primaryCapsule.SetThemeMode(_config.DockTheme);
            if (_secondaryCapsule != null) _secondaryCapsule.SetThemeMode(_config.DockTheme);
            PopulatePrimaryRail();
            if (!string.IsNullOrEmpty(prevActive))
            {
                DockCategory cat = FindCategory(prevActive);
                if (cat != null && string.IsNullOrWhiteSpace(cat.DirectActionPath))
                {
                    OnPrimaryCategoryHover(cat, null);
                    return;
                }
            }
            CloseSecondaryFlyout();
        }

        public void ShowDockFromTray()
        {
            PositionWindow();
            ShowDockAnimated();
            if (_config != null && _config.Categories != null && _config.Categories.Count > 0)
            {
                PrimaryTileRefs first = _primaryTiles.Count > 0 ? _primaryTiles[0] : null;
                if (_config.Categories[0] != null) OnPrimaryCategoryHover(_config.Categories[0], first);
            }
        }

        public void ShowWelcomePeek()
        {
            ShowDockAnimated();
            if (_config != null && _config.Categories != null && _config.Categories.Count > 0)
            {
                PrimaryTileRefs first = _primaryTiles.Count > 0 ? _primaryTiles[0] : null;
                if (_config.Categories[0] != null) OnPrimaryCategoryHover(_config.Categories[0], first);
            }
            _outsideSince = DateTime.UtcNow.AddSeconds(2.8);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_MOUSEACTIVATE)
            {
                if (!_isModalOpen && !_isContextMenuOpen)
                {
                    handled = true;
                    return new IntPtr(MA_NOACTIVATE);
                }
            }
            else if (msg == WM_DISPLAYCHANGE || msg == WM_DPICHANGED || (msg == WM_SETTINGCHANGE && wParam == (IntPtr)SPI_SETWORKAREA))
            {
                Dispatcher.BeginInvoke(new Action(RefreshLayoutForDisplayChange), DispatcherPriority.Background);
            }
            return IntPtr.Zero;
        }

        private void RefreshLayoutForDisplayChange()
        {
            try
            {
                PositionWindow();
                if (_primaryScroll != null)
                {
                    _primaryScroll.MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height * 0.74);
                }
                if (_secondaryScroll != null)
                {
                    _secondaryScroll.MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height * 0.94 - 95);
                }
                _lastCapture = null;
                UpdateCaptureBounds();
                if (_isDockVisible)
                {
                    RefreshLiveBackdropAndTheme();
                }
            }
            catch { }
        }

        private void CancelTileDrag()
        {
            _priMouseDown = false;
            _secMouseDown = false;
            if (_longPressTimer != null)
            {
                try { _longPressTimer.Stop(); } catch { }
            }
            _isDraggingTile = false;

            if (_draggedPrimaryRef != null)
            {
                PrimaryTileRefs p = _draggedPrimaryRef;
                _draggedPrimaryRef = null;
                try
                {
                    if (p.FloatOffset != null) p.FloatOffset.Y = 0.0;
                    p.TargetScale = 1.0;
                    if (p.SlotGrid != null)
                    {
                        if (p.SlotGrid.IsMouseCaptured) p.SlotGrid.ReleaseMouseCapture();
                        p.SlotGrid.Cursor = Cursors.Hand;
                        Panel.SetZIndex(p.SlotGrid, 0);
                    }
                }
                catch { }
            }

            if (_draggedSecondaryRef != null)
            {
                SecondaryTileRefs s = _draggedSecondaryRef;
                _draggedSecondaryRef = null;
                try
                {
                    if (s.FloatOffset != null) s.FloatOffset.Y = 0.0;
                    s.TargetScale = 1.0;
                    if (s.Card != null)
                    {
                        if (s.Card.IsMouseCaptured) s.Card.ReleaseMouseCapture();
                        s.Card.Cursor = Cursors.Hand;
                        Panel.SetZIndex(s.Card, 0);
                    }
                }
                catch { }
            }
        }

        private void PositionWindow()
        {
            Rect workArea = SystemParameters.WorkArea;
            Width = 316;
            Height = workArea.Height;
            Left = workArea.Right - Width;
            Top = workArea.Top;
        }

        private void BuildUi()
        {
            _rootGrid = new Grid
            {
                Background = Brushes.Transparent,
                ClipToBounds = false
            };

            _dockContainer = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
                ClipToBounds = false
            };
            _dockContainer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _dockContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _dockContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _dockContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Secondary Left Pure-Liquid Capsule (pillWidth=98, bulgePad=22 -> width=142)
            _secondaryCapsule = new LiquidGlassCapsule(98, 22)
            {
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                RenderTransform = new TranslateTransform(24, 0),
                AllowDrop = true
            };
            _secondaryCapsule.SetThemeMode(_config != null ? _config.DockTheme : "liquid-glass");
            _secondaryCapsule.DragOver += OnSecondaryDragOver;
            _secondaryCapsule.Drop += OnSecondaryDrop;
            _secondaryCapsule.MouseLeave += delegate
            {
                _targetSecBulgeAmp = 0.0;
                ClearSecondaryHover();
            };

            Grid secLayout = new Grid();
            secLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            secLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _secondaryScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height * 0.94 - 95),
                PanningMode = PanningMode.VerticalOnly
            };
            _secondaryItemsPanel = new StackPanel
            {
                Margin = new Thickness(0, 2, 0, 2)
            };
            _secondaryScroll.Content = _secondaryItemsPanel;
            Grid.SetRow(_secondaryScroll, 0);
            secLayout.Children.Add(_secondaryScroll);

            StackPanel secFooter = new StackPanel();
            secFooter.Children.Add(CreateDivider());
            _secondaryPlusBtn = CreateAddButton("Add Item", out _secondaryPlusIcon, delegate { OnAddItemClicked(); });
            secFooter.Children.Add(_secondaryPlusBtn);
            Grid.SetRow(secFooter, 1);
            secLayout.Children.Add(secFooter);

            _secondaryCapsule.SetInnerContent(secLayout);
            _secondaryCapsule.MouseLeave += delegate
            {
                _hoveredSecondaryIdx = -1;
                _targetSecFloatingPillOpacity = 0.0;
                for (int k = 0; k < _secondaryTiles.Count; k++)
                {
                    _secondaryTiles[k].TargetScale = 1.0;
                }
                EnsureRenderLoop();
            };

            _secFloatingPillTransform = new TranslateTransform(12, 44);
            _secFloatingPillText = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 11.0,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _secFloatingPill = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(10, 3.5, 10, 3.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-36, -12, 0, 0),
                IsHitTestVisible = false,
                Opacity = 0.0,
                RenderTransform = _secFloatingPillTransform,
                Child = _secFloatingPillText
            };
            Panel.SetZIndex(_secFloatingPill, 50);
            _secondaryCapsule.Children.Add(_secFloatingPill);

            // Narrow invisible hit bridge between Secondary bulge pad and Primary bulge pad
            _hoverBridge = new Border
            {
                Width = 2,
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            // Primary Right Pure-Liquid Capsule (pillWidth=68, bulgePad=24 -> width=116)
            _priDropScale = new ScaleTransform(1.0, 1.0);
            _priTranslate = new TranslateTransform(48, 0);
            TransformGroup priTg = new TransformGroup();
            priTg.Children.Add(_priDropScale);
            priTg.Children.Add(_priTranslate);
            _primaryCapsule = new LiquidGlassCapsule(68, 24)
            {
                RenderTransformOrigin = new Point(1.0, 0.5),
                RenderTransform = priTg,
                AllowDrop = true
            };
            _primaryCapsule.SetThemeMode(_config != null ? _config.DockTheme : "liquid-glass");
            _primaryCapsule.DragOver += OnPrimaryDragOver;
            _primaryCapsule.Drop += OnPrimaryDrop;
            Panel.SetZIndex(_primaryCapsule, 5);

            Grid priLayout = new Grid { ClipToBounds = false, VerticalAlignment = VerticalAlignment.Center };
            priLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            priLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _primaryScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height * 0.74),
                PanningMode = PanningMode.VerticalOnly,
                ClipToBounds = false
            };
            _primaryItemsPanel = new StackPanel
            {
                Margin = new Thickness(0, 2, 0, 2),
                ClipToBounds = false
            };
            _primaryScroll.Content = _primaryItemsPanel;
            Grid.SetRow(_primaryScroll, 0);
            priLayout.Children.Add(_primaryScroll);

            StackPanel priFooter = new StackPanel();
            priFooter.Children.Add(CreateDivider());
            _primaryPlusBtn = CreateAddButton("Add Category", out _primaryPlusIcon, delegate { OnAddCategoryClicked(); });
            priFooter.Children.Add(_primaryPlusBtn);
            Grid.SetRow(priFooter, 1);
            priLayout.Children.Add(priFooter);

            _primaryCapsule.SetInnerContent(priLayout);

            // Unclipped floating hover pill placed directly on _primaryCapsule overlay layer
            _floatingPillTransform = new TranslateTransform(12, 44);
            _floatingPillText = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 11.0,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _floatingPill = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(10, 3.5, 10, 3.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-36, -12, 0, 0),
                IsHitTestVisible = false,
                Opacity = 0.0,
                RenderTransform = _floatingPillTransform,
                Child = _floatingPillText
            };
            Panel.SetZIndex(_floatingPill, 50);
            _primaryCapsule.Children.Add(_floatingPill);

            Grid.SetColumn(_secondaryCapsule, 0);
            Grid.SetColumn(_hoverBridge, 1);
            Grid.SetColumn(_primaryCapsule, 2);
            _dockContainer.Children.Add(_secondaryCapsule);
            _dockContainer.Children.Add(_hoverBridge);
            _dockContainer.Children.Add(_primaryCapsule);

            _rootGrid.Children.Add(_dockContainer);
            Content = _rootGrid;
        }

        private Border CreateDivider()
        {
            return new Border
            {
                Height = 1,
                Margin = new Thickness(12, 6, 12, 6),
                Background = new SolidColorBrush(Color.FromArgb(40, 120, 145, 175))
            };
        }

        private Border CreateAddButton(string tooltipText, out TextBlock plusLabel, Action onClick)
        {
            Border btn = new Border
            {
                Height = 36,
                Margin = new Thickness(6, 2, 6, 2),
                CornerRadius = new CornerRadius(14),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = tooltipText
            };

            TextBlock plus = new TextBlock
            {
                Text = "\uE710",
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromArgb(215, 28, 42, 62)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            btn.Child = plus;
            plusLabel = plus;

            btn.MouseEnter += delegate
            {
                btn.Background = new SolidColorBrush(_isLightTheme
                    ? Color.FromArgb(85, 255, 255, 255)
                    : Color.FromArgb(45, 255, 255, 255));
            };
            btn.MouseLeave += delegate
            {
                btn.Background = Brushes.Transparent;
            };
            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                onClick();
            };

            return btn;
        }

        private Color ParseAccent(string hex)
        {
            try
            {
                return (Color)ColorConverter.ConvertFromString(hex);
            }
            catch
            {
                return Color.FromRgb(56, 189, 248);
            }
        }

        private void ApplyAdaptiveTheme(bool isLight)
        {
            _isLightTheme = isLight;
            _primaryCapsule.ApplyTheme(isLight);
            _secondaryCapsule.ApplyTheme(isLight);

            bool useDarkOverlayUi = !isLight || (_config != null && !string.IsNullOrWhiteSpace(_config.DockTheme) && !string.Equals(_config.DockTheme, "liquid-glass", StringComparison.OrdinalIgnoreCase));
            Color plusColor = useDarkOverlayUi
                ? Color.FromArgb(235, 236, 244, 255)
                : Color.FromArgb(220, 30, 44, 66);
            _primaryPlusIcon.Foreground = new SolidColorBrush(plusColor);
            _secondaryPlusIcon.Foreground = new SolidColorBrush(plusColor);

            Color secTextColor = useDarkOverlayUi
                ? Color.FromArgb(220, 235, 242, 250)
                : Color.FromArgb(230, 22, 34, 52);
            foreach (TextBlock lbl in _secondaryLabels)
            {
                lbl.Foreground = new SolidColorBrush(secTextColor);
            }

            _floatingPill.Background = new SolidColorBrush(useDarkOverlayUi
                ? Color.FromArgb(230, 16, 21, 33)
                : Color.FromArgb(245, 255, 255, 255));
            _floatingPill.BorderBrush = new SolidColorBrush(useDarkOverlayUi
                ? Color.FromArgb(140, 148, 195, 255)
                : Color.FromArgb(220, 255, 255, 255));
            _floatingPillText.Foreground = new SolidColorBrush(useDarkOverlayUi
                ? Colors.White
                : Color.FromRgb(18, 28, 46));

            if (_secFloatingPill != null && _secFloatingPillText != null)
            {
                _secFloatingPill.Background = new SolidColorBrush(useDarkOverlayUi
                    ? Color.FromArgb(230, 16, 21, 33)
                    : Color.FromArgb(245, 255, 255, 255));
                _secFloatingPill.BorderBrush = new SolidColorBrush(useDarkOverlayUi
                    ? Color.FromArgb(140, 148, 195, 255)
                    : Color.FromArgb(220, 255, 255, 255));
                _secFloatingPillText.Foreground = new SolidColorBrush(useDarkOverlayUi
                    ? Colors.White
                    : Color.FromRgb(18, 28, 46));
            }

            foreach (PrimaryTileRefs t in _primaryTiles)
            {
                RadialGradientBrush haloGrad = new RadialGradientBrush();
                haloGrad.GradientOrigin = new Point(0.32, 0.28);
                haloGrad.Center = new Point(0.5, 0.5);
                haloGrad.GradientStops.Add(new GradientStop(Color.FromArgb(42, 255, 255, 255), 0.0));
                haloGrad.GradientStops.Add(new GradientStop(Color.FromArgb(14, 186, 230, 253), 0.68));
                haloGrad.GradientStops.Add(new GradientStop(isLight
                    ? Color.FromArgb(150, 255, 255, 255)
                    : Color.FromArgb(135, t.AccentColor.R, t.AccentColor.G, t.AccentColor.B), 0.94));
                haloGrad.GradientStops.Add(new GradientStop(Color.FromArgb(20, 255, 255, 255), 1.0));
                t.LensHalo.Background = haloGrad;

                LinearGradientBrush haloRim = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1)
                };
                haloRim.GradientStops.Add(new GradientStop(Color.FromArgb(235, 255, 255, 255), 0.0));
                haloRim.GradientStops.Add(new GradientStop(Color.FromArgb(95, 22, 72, 130), 0.52));
                haloRim.GradientStops.Add(new GradientStop(Color.FromArgb(205, 255, 255, 255), 1.0));
                t.LensHalo.BorderBrush = haloRim;
            }
        }

        private void PopulatePrimaryRail()
        {
            CancelTileDrag();
            _primaryItemsPanel.Children.Clear();
            _primaryTiles.Clear();

            if (_config == null || _config.Categories == null) return;
            int priIdx = 0;
            foreach (DockCategory cat in _config.Categories)
            {
                if (cat == null) continue;
                DockCategory localCat = cat;
                Color accent = ParseAccent(localCat.AccentHex);

                Grid slot = new Grid
                {
                    Width = 60,
                    Height = 58,
                    Margin = new Thickness(0, 3, 0, 3),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    ClipToBounds = false
                };

                // Liquid Glass luminous spherical bubble behind hovered icon (zero DropShadowEffect!)
                Border lensHalo = new Border
                {
                    Width = 54,
                    Height = 54,
                    CornerRadius = new CornerRadius(27),
                    BorderThickness = new Thickness(1.4),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.0,
                    IsHitTestVisible = false
                };

                ScaleTransform scale = new ScaleTransform(1.0, 1.0);
                RotateTransform rot = new RotateTransform(0.0);
                TranslateTransform floatOff = new TranslateTransform(0.0, 0.0);
                TransformGroup tg = new TransformGroup();
                tg.Children.Add(scale);
                tg.Children.Add(rot);
                tg.Children.Add(floatOff);

                Border tileHitBox = new Border
                {
                    Width = 54,
                    Height = 54,
                    Background = Brushes.Transparent,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = tg,
                    Cursor = Cursors.Hand
                };
                tileHitBox.Child = BuildCategoryIcon(localCat, accent);

                slot.Children.Add(lensHalo);
                slot.Children.Add(tileHitBox);

                PrimaryTileRefs refs = new PrimaryTileRefs
                {
                    Category = localCat,
                    SlotGrid = slot,
                    LensHalo = lensHalo,
                    TileHitBox = tileHitBox,
                    Scale = scale,
                    FloatRotate = rot,
                    FloatOffset = floatOff,
                    FloatPhase = priIdx * 1.15,
                    AccentColor = accent
                };
                priIdx++;
                _primaryTiles.Add(refs);

                if (string.Equals(localCat.Id, "recycle-bin", StringComparison.OrdinalIgnoreCase))
                {
                    slot.AllowDrop = true;
                    slot.DragOver += delegate(object s, DragEventArgs e)
                    {
                        if (e.Data.GetDataPresent(DataFormats.FileDrop))
                        {
                            e.Effects = DragDropEffects.Move;
                            e.Handled = true;
                        }
                    };
                    slot.Drop += OnRecycleBinDrop;
                }

                slot.MouseEnter += delegate
                {
                    if (_isDraggingTile) return;
                    OnPrimaryCategoryHover(localCat, refs);
                };
                double priDragStartY = 0.0;
                slot.MouseLeave += delegate
                {
                    if (!_isDraggingTile)
                    {
                        _priMouseDown = false;
                        if (_longPressTimer != null) _longPressTimer.Stop();
                    }
                };
                slot.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    _priMouseDown = true;
                    refs.CurrentScale = 0.94;
                    priDragStartY = e.GetPosition(_primaryItemsPanel).Y;
                    if (_longPressTimer != null) _longPressTimer.Stop();
                    _longPressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                    _longPressTimer.Tick += delegate
                    {
                        _longPressTimer.Stop();
                        if (!_priMouseDown || Mouse.LeftButton != MouseButtonState.Pressed) return;
                        _isDraggingTile = true;
                        _draggedPrimaryRef = refs;
                        slot.CaptureMouse();
                        slot.Cursor = Cursors.SizeAll;
                        Panel.SetZIndex(slot, 99);
                        refs.TargetScale = 1.24;
                        HideSecondarySmooth();
                        _targetFloatingPillOpacity = 0.0;
                        EnsureRenderLoop();
                    };
                    _longPressTimer.Start();
                };
                slot.MouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (!_isDraggingTile || _draggedPrimaryRef != refs) return;
                    double curY = e.GetPosition(_primaryItemsPanel).Y;
                    double dy = curY - priDragStartY;
                    refs.FloatOffset.Y = Math.Max(-80.0, Math.Min(80.0, dy));

                    int idx = _primaryTiles.IndexOf(refs);
                    if (idx < 0) return;
                    if (dy < -32.0 && idx > 0)
                    {
                        SwapPrimaryCategories(idx, idx - 1);
                        priDragStartY -= 64.0;
                        refs.FloatOffset.Y = curY - priDragStartY;
                    }
                    else if (dy > 32.0 && idx < _primaryTiles.Count - 1)
                    {
                        SwapPrimaryCategories(idx, idx + 1);
                        priDragStartY += 64.0;
                        refs.FloatOffset.Y = curY - priDragStartY;
                    }
                };
                slot.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    _priMouseDown = false;
                    if (_longPressTimer != null) _longPressTimer.Stop();
                    if (_isDraggingTile && _draggedPrimaryRef == refs)
                    {
                        _isDraggingTile = false;
                        _draggedPrimaryRef = null;
                        slot.ReleaseMouseCapture();
                        slot.Cursor = Cursors.Hand;
                        Panel.SetZIndex(slot, 0);
                        refs.FloatOffset.Y = 0.0;
                        refs.TargetScale = 1.0;
                        SaveConfigAndNotify();
                        e.Handled = true;
                        return;
                    }
                    if (!string.IsNullOrWhiteSpace(localCat.DirectActionPath))
                    {
                        e.Handled = true;
                        LaunchDirectAction(localCat.DirectActionPath);
                    }
                };

                tileHitBox.ContextMenu = CreateCategoryContextMenu(localCat);
                _primaryItemsPanel.Children.Add(slot);
            }

            ApplyAdaptiveTheme(_isLightTheme);
        }

        private UIElement BuildCategoryIcon(DockCategory cat, Color accent)
        {
            string iconFile = FindCustomCategoryIconPath(cat);
            if (!string.IsNullOrWhiteSpace(iconFile))
            {
                BitmapSource bmp = LoadPngIcon(iconFile);
                if (bmp == null && iconFile.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                {
                    bmp = IconExtractor.GetIcon(iconFile, iconFile);
                }
                if (bmp != null)
                {
                    Image img = new Image
                    {
                        Source = bmp,
                        Width = 42,
                        Height = 42,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    return img;
                }
            }

            if (!string.IsNullOrWhiteSpace(cat.CustomIconPath))
            {
                string rawCustom = cat.CustomIconPath.Trim().Trim('"');
                if (!IconExtractor.IsUncPath(rawCustom))
                {
                    string resolvedCustom = Path.IsPathRooted(rawCustom)
                        ? rawCustom
                        : Path.Combine(ConfigStore.GetStateDirectory(), rawCustom);
                    if (!File.Exists(resolvedCustom) && !Path.IsPathRooted(rawCustom))
                    {
                        resolvedCustom = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, rawCustom);
                    }
                    if (!IconExtractor.IsUncPath(resolvedCustom))
                    {
                        BitmapSource shellBmp = IconExtractor.GetIcon(resolvedCustom, resolvedCustom);
                        if (shellBmp != null)
                        {
                            Image img = new Image
                            {
                                Source = shellBmp,
                                Width = 36,
                                Height = 36,
                                Stretch = Stretch.Uniform
                            };
                            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                            return img;
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(cat.FolderPath) && !IconExtractor.IsUncPath(cat.FolderPath))
            {
                BitmapSource folderCustom = IconExtractor.TryExtractFolderCustomIcon(cat.FolderPath);
                if (folderCustom != null)
                {
                    Image img = new Image
                    {
                        Source = folderCustom,
                        Width = 36,
                        Height = 36,
                        Stretch = Stretch.Uniform
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    return img;
                }
            }

            return new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(cat.Glyph) ? "\uE8F1" : cat.Glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 23,
                Foreground = new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static string StripInvalidFileNameChars(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            char[] invalid = Path.GetInvalidFileNameChars();
            System.Text.StringBuilder sb = new System.Text.StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                bool bad = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (ch == invalid[j]) { bad = true; break; }
                }
                if (!bad) sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        private string FindCustomCategoryIconPath(DockCategory cat)
        {
            if (cat == null) return null;
            try
            {
                string dir = Path.GetDirectoryName(typeof(MainWindow).Assembly.Location);
                if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;

                if (!string.IsNullOrWhiteSpace(cat.CustomIconPath))
                {
                    string raw = cat.CustomIconPath.Trim().Trim('"');
                    if (!IconExtractor.IsUncPath(raw))
                    {
                        string resolved = Path.IsPathRooted(raw)
                            ? raw
                            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, raw);
                        if (!File.Exists(resolved) && !Path.IsPathRooted(raw))
                        {
                            resolved = Path.Combine(dir, raw);
                        }
                        if (!IconExtractor.IsUncPath(resolved) && File.Exists(resolved))
                        {
                            string ext = Path.GetExtension(resolved).ToLowerInvariant();
                            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".ico") return resolved;
                        }
                    }
                }

                string iconsDir = Path.Combine(dir, "icons");
                if (!Directory.Exists(iconsDir)) return null;
                string fullIconsDir = Path.GetFullPath(iconsDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;

                string safeId = StripInvalidFileNameChars(cat.Id);
                string safeNameSlug = StripInvalidFileNameChars((cat.Name ?? "").ToLowerInvariant().Replace(" ", "-"));
                string[] candidates = new string[]
                {
                    !string.IsNullOrEmpty(safeId) ? Path.Combine(iconsDir, safeId + ".png") : null,
                    !string.IsNullOrEmpty(safeNameSlug) ? Path.Combine(iconsDir, safeNameSlug + ".png") : null
                };
                foreach (string c in candidates)
                {
                    if (string.IsNullOrWhiteSpace(c)) continue;
                    string fullC = Path.GetFullPath(c);
                    if (fullC.StartsWith(fullIconsDir, StringComparison.OrdinalIgnoreCase) && File.Exists(fullC))
                    {
                        return fullC;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private BitmapSource LoadPngIcon(string path)
        {
            BitmapSource cached;
            if (_customIconCache.TryGetValue(path, out cached)) return cached;

            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 96;
                    bi.StreamSource = fs;
                    bi.EndInit();
                    bi.Freeze();
                    _customIconCache[path] = bi;
                    return bi;
                }
            }
            catch
            {
                return null;
            }
        }

        private void OnPrimaryCategoryHover(DockCategory cat, PrimaryTileRefs hoveredRefs)
        {
            if (cat == null) return;
            _hoveredPrimaryId = cat.Id;

            if (hoveredRefs == null)
            {
                foreach (PrimaryTileRefs r in _primaryTiles)
                {
                    if (string.Equals(r.Category.Id, cat.Id, StringComparison.Ordinal))
                    {
                        hoveredRefs = r;
                        break;
                    }
                }
            }

            int hoveredIndex = hoveredRefs != null ? _primaryTiles.IndexOf(hoveredRefs) : -1;
            for (int i = 0; i < _primaryTiles.Count; i++)
            {
                PrimaryTileRefs t = _primaryTiles[i];
                bool isHovered = string.Equals(t.Category.Id, cat.Id, StringComparison.Ordinal);
                bool isNeighbor = hoveredIndex >= 0 && Math.Abs(i - hoveredIndex) == 1;
                t.IsHovered = isHovered;
                t.TargetOpacity = isHovered ? 1.0 : 0.45;
                t.TargetScale = isHovered ? 1.32 : (isNeighbor ? 1.05 : 0.88);
                t.TargetHaloOpacity = isHovered ? 1.0 : 0.0;
            }

            // Compute organic bulge Y inside primary capsule + update unclipped floating pill
            _floatingPillText.Text = cat.Name;
            _targetFloatingPillOpacity = 1.0;
            _targetFloatingPillX = 0.0;
            if (hoveredRefs != null)
            {
                try
                {
                    if (_primaryCapsule.ActualHeight > 0 && hoveredRefs.SlotGrid.ActualHeight > 0)
                    {
                        Point p = hoveredRefs.SlotGrid.TransformToAncestor(_primaryCapsule).Transform(
                            new Point(0, hoveredRefs.SlotGrid.ActualHeight * 0.5));
                        _targetPriBulgeY = p.Y;
                    }
                    else
                    {
                        int idx = _primaryTiles.IndexOf(hoveredRefs);
                        _targetPriBulgeY = 40.0 + Math.Max(0, idx) * 62.0;
                    }
                }
                catch
                {
                    _targetPriBulgeY = 44.0;
                }
                _targetPriBulgeAmp = 5.5;
                _targetFloatingPillY = _targetPriBulgeY;
            }

            // Direct-action primary tiles (like Recycle Bin) do not open an empty secondary list
            if (!string.IsNullOrWhiteSpace(cat.DirectActionPath))
            {
                HideSecondarySmooth();
                EnsureRenderLoop();
                return;
            }

            bool categoryChanged = !string.Equals(_activeCategoryId, cat.Id, StringComparison.Ordinal);
            _activeCategoryId = cat.Id;
            if (categoryChanged || !_secondaryOpen)
            {
                PopulateSecondaryFlyout(cat);
                ShowSecondarySmooth();
            }
            EnsureRenderLoop();
        }

        private void ResetPrimaryTileStates()
        {
            _hoveredPrimaryId = null;
            _activeCategoryId = null;
            _targetPriBulgeAmp = 0.0;
            _targetSecBulgeAmp = 0.0;
            _targetFloatingPillOpacity = 0.0;
            _targetFloatingPillX = 12.0;

            foreach (PrimaryTileRefs t in _primaryTiles)
            {
                t.IsHovered = false;
                t.TargetOpacity = 1.0;
                t.TargetScale = 1.0;
                t.TargetHaloOpacity = 0.0;
            }
            ClearSecondaryHover();
        }

        private void ClearSecondaryHover()
        {
            _hoveredSecondaryIdx = -1;
            foreach (SecondaryTileRefs s in _secondaryTiles)
            {
                s.TargetScale = 1.0;
            }
        }

        private void PopulateSecondaryFlyout(DockCategory cat)
        {
            CancelTileDrag();
            _secondaryItemsPanel.Children.Clear();
            _secondaryTiles.Clear();
            _secondaryLabels.Clear();
            _hoveredSecondaryIdx = -1;
            _targetSecBulgeAmp = 0.0;

            List<DockItem> items = ConfigStore.ResolveCategoryItems(cat);

            if (items.Count == 0)
            {
                TextBlock emptyLbl = new TextBlock
                {
                    Text = "Empty\nUse + below",
                    Foreground = new SolidColorBrush(_isLightTheme
                        ? Color.FromArgb(180, 45, 62, 88)
                        : Color.FromArgb(160, 200, 210, 225)),
                    FontSize = 10.2,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(4, 16, 4, 16),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _secondaryLabels.Add(emptyLbl);
                _secondaryItemsPanel.Children.Add(emptyLbl);
                return;
            }

            for (int idx = 0; idx < items.Count; idx++)
            {
                _secondaryItemsPanel.Children.Add(CreateSecondaryItemTile(cat, items[idx], idx));
            }
            _secondaryScroll.ScrollToTop();
        }

        private UIElement CreateSecondaryItemTile(DockCategory parentCat, DockItem item, int index)
        {
            Border card = new Border
            {
                Width = 86,
                Margin = new Thickness(0, 0.5, 0, 0.5),
                Padding = new Thickness(3, 2.2, 3, 2.2),
                CornerRadius = new CornerRadius(13),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Center,
                ClipToBounds = false
            };

            StackPanel stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                ClipToBounds = false
            };

            ScaleTransform iconScale = new ScaleTransform(1.0, 1.0);
            RotateTransform iconRotate = new RotateTransform(0.0);
            TranslateTransform iconFloat = new TranslateTransform(0.0, 0.0);
            TransformGroup iconTg = new TransformGroup();
            iconTg.Children.Add(iconScale);
            iconTg.Children.Add(iconRotate);
            iconTg.Children.Add(iconFloat);

            FrameworkElement iconVisual;
            BitmapSource iconBmp = IconExtractor.GetIcon(item.Path, item.CustomIconPath);
            if (iconBmp != null)
            {
                Image img = new Image
                {
                    Source = iconBmp,
                    Width = 30,
                    Height = 30,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = iconTg
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                iconVisual = img;
            }
            else
            {
                Border badge = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(9),
                    Background = new SolidColorBrush(Color.FromArgb(50, 56, 189, 248)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = iconTg,
                    Child = new TextBlock
                    {
                        Text = IconExtractor.IsWebUrl(item.Path) ? "\uE774" : "\uE7C3",
                        FontFamily = new FontFamily("Segoe Fluent Icons"),
                        FontSize = 16,
                        Foreground = new SolidColorBrush(_isLightTheme ? Color.FromRgb(20, 42, 74) : Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                iconVisual = badge;
            }
            stack.Children.Add(iconVisual);

            card.Padding = new Thickness(6, 7, 6, 7);
            card.Margin = new Thickness(4, 2, 4, 2);
            card.Child = stack;

            SecondaryTileRefs sRef = new SecondaryTileRefs
            {
                Index = index,
                Item = item,
                Card = card,
                IconVisual = iconVisual,
                IconScale = iconScale,
                FloatRotate = iconRotate,
                FloatOffset = iconFloat,
                FloatPhase = index * 0.72
            };
            _secondaryTiles.Add(sRef);

            card.MouseEnter += delegate
            {
                _hoveredSecondaryIdx = sRef.Index;
                for (int k = 0; k < _secondaryTiles.Count; k++)
                {
                    int dist = Math.Abs(k - sRef.Index);
                    if (dist == 0) _secondaryTiles[k].TargetScale = 1.30;
                    else if (dist == 1) _secondaryTiles[k].TargetScale = 1.10;
                    else _secondaryTiles[k].TargetScale = 1.0;
                }

                if (_secFloatingPillText != null)
                {
                    _secFloatingPillText.Text = item.Name ?? "";
                    _targetSecFloatingPillOpacity = 1.0;
                    _targetSecFloatingPillX = 0.0;
                }

                try
                {
                    if (_secondaryCapsule.ActualHeight > 0 && card.ActualHeight > 0)
                    {
                        Point p = card.TransformToAncestor(_secondaryCapsule).Transform(new Point(0, card.ActualHeight * 0.5));
                        _targetSecBulgeY = p.Y;
                        _targetSecBulgeAmp = 4.5;
                        _targetSecFloatingPillY = p.Y;
                    }
                }
                catch { }
                EnsureRenderLoop();
            };
            double secDragStartY = 0.0;
            card.MouseLeave += delegate
            {
                if (!_isDraggingTile)
                {
                    _secMouseDown = false;
                    if (_longPressTimer != null) _longPressTimer.Stop();
                }
            };
            card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _secMouseDown = true;
                sRef.CurrentScale = Math.Max(0.92, sRef.CurrentScale - 0.10);
                if (parentCat != null && !string.IsNullOrWhiteSpace(parentCat.FolderPath))
                {
                    return;
                }
                secDragStartY = e.GetPosition(_secondaryItemsPanel).Y;
                if (_longPressTimer != null) _longPressTimer.Stop();
                _longPressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                _longPressTimer.Tick += delegate
                {
                    _longPressTimer.Stop();
                    if (!_secMouseDown || Mouse.LeftButton != MouseButtonState.Pressed) return;
                    _isDraggingTile = true;
                    _draggedSecondaryRef = sRef;
                    card.CaptureMouse();
                    card.Cursor = Cursors.SizeAll;
                    Panel.SetZIndex(card, 99);
                    sRef.TargetScale = 1.24;
                    _targetSecFloatingPillOpacity = 0.0;
                    EnsureRenderLoop();
                };
                _longPressTimer.Start();
            };
            card.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_isDraggingTile || _draggedSecondaryRef != sRef) return;
                double curY = e.GetPosition(_secondaryItemsPanel).Y;
                double dy = curY - secDragStartY;
                sRef.FloatOffset.Y = Math.Max(-70.0, Math.Min(70.0, dy));

                int idx = _secondaryTiles.IndexOf(sRef);
                if (idx < 0) return;
                if (dy < -24.0 && idx > 0)
                {
                    SwapSecondaryItems(parentCat, idx, idx - 1);
                    secDragStartY -= 48.0;
                    sRef.FloatOffset.Y = curY - secDragStartY;
                }
                else if (dy > 24.0 && idx < _secondaryTiles.Count - 1)
                {
                    SwapSecondaryItems(parentCat, idx, idx + 1);
                    secDragStartY += 48.0;
                    sRef.FloatOffset.Y = curY - secDragStartY;
                }
            };
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                _secMouseDown = false;
                if (_longPressTimer != null) _longPressTimer.Stop();
                if (_isDraggingTile && _draggedSecondaryRef == sRef)
                {
                    _isDraggingTile = false;
                    _draggedSecondaryRef = null;
                    card.ReleaseMouseCapture();
                    card.Cursor = Cursors.Hand;
                    Panel.SetZIndex(card, 0);
                    sRef.FloatOffset.Y = 0.0;
                    sRef.TargetScale = 1.0;
                    SaveConfigAndNotify();
                    e.Handled = true;
                    return;
                }
                e.Handled = true;
                LaunchItem(item.Path);
            };

            card.ContextMenu = CreateItemContextMenu(parentCat, item);
            return card;
        }

        private void SwapPrimaryCategories(int i, int j)
        {
            if (_config == null || _config.Categories == null) return;
            if (i < 0 || j < 0 || i >= _config.Categories.Count || j >= _config.Categories.Count) return;

            DockCategory tmpCat = _config.Categories[i];
            _config.Categories[i] = _config.Categories[j];
            _config.Categories[j] = tmpCat;

            PrimaryTileRefs tmpRef = _primaryTiles[i];
            _primaryTiles[i] = _primaryTiles[j];
            _primaryTiles[j] = tmpRef;

            UIElement el = _primaryItemsPanel.Children[i];
            _isSwappingTiles = true;
            try
            {
                _primaryItemsPanel.Children.RemoveAt(i);
                _primaryItemsPanel.Children.Insert(j, el);
                if (_isDraggingTile) el.CaptureMouse();
            }
            finally
            {
                _isSwappingTiles = false;
            }
        }

        private void SwapSecondaryItems(DockCategory cat, int i, int j)
        {
            if (cat == null) return;
            if (cat.Items == null || cat.Items.Count < _secondaryTiles.Count)
            {
                cat.Items = new List<DockItem>();
                for (int k = 0; k < _secondaryTiles.Count; k++)
                {
                    cat.Items.Add(_secondaryTiles[k].Item);
                }
            }
            if (i < 0 || j < 0 || i >= cat.Items.Count || j >= cat.Items.Count) return;

            DockItem tmpItem = cat.Items[i];
            cat.Items[i] = cat.Items[j];
            cat.Items[j] = tmpItem;

            SecondaryTileRefs tmpRef = _secondaryTiles[i];
            _secondaryTiles[i] = _secondaryTiles[j];
            _secondaryTiles[j] = tmpRef;
            for (int k = 0; k < _secondaryTiles.Count; k++)
            {
                _secondaryTiles[k].Index = k;
            }

            UIElement el = _secondaryItemsPanel.Children[i];
            _isSwappingTiles = true;
            try
            {
                _secondaryItemsPanel.Children.RemoveAt(i);
                _secondaryItemsPanel.Children.Insert(j, el);
                if (_isDraggingTile) el.CaptureMouse();
            }
            finally
            {
                _isSwappingTiles = false;
            }
        }

        private void BeginModal()
        {
            _modalDepth++;
            _isModalOpen = true;
            StopLiveBackdropStream();
        }

        private void EndModal()
        {
            if (_modalDepth > 0) _modalDepth--;
            _isModalOpen = _modalDepth > 0;
            ResumeAfterModalOrMenu();
        }

        private void ResumeAfterModalOrMenu()
        {
            _outsideSince = null;
            if (_isDockVisible && !_isModalOpen && !_isContextMenuOpen && !_isClosed)
            {
                StartLiveBackdropStream();
                EnsureRenderLoop();
            }
        }

        private static bool ContainsArabic(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '\u0600' && c <= '\u06FF') return true;
            }
            return false;
        }

        private void ShowOwnedMessage(string text, string caption, MessageBoxButton buttons, MessageBoxImage icon)
        {
            if (_isClosed) return;
            BeginModal();
            try
            {
                if (IsVisible) MessageBox.Show(this, text, caption, buttons, icon);
                else MessageBox.Show(text, caption, buttons, icon);
            }
            finally
            {
                EndModal();
            }
        }

        private void LaunchDirectAction(string directActionPath)
        {
            if (string.IsNullOrWhiteSpace(directActionPath)) return;
            LaunchItem(directActionPath.Trim().Trim('"'));
        }

        private void LaunchItem(string localPath)
        {
            if (string.IsNullOrWhiteSpace(localPath)) return;
            string errorMessage;
            if (LaunchGuard.TryLaunch(localPath, out errorMessage))
            {
                HideDockImmediate();
                return;
            }
            ShowOwnedMessage("Could not open:\n" + localPath + "\n\n" + (errorMessage ?? "Invalid path."), "Dockly", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void ShowSecondarySmooth()
        {
            _hoverBridge.Visibility = Visibility.Visible;
            if (!_secondaryOpen)
            {
                _secondaryOpen = true;
                _secondaryCapsule.Visibility = Visibility.Visible;
                _secSlideX = 16.0;
                _secOpacity = 0.0;
            }
            _targetSecSlideX = 0.0;
            _targetSecOpacity = 1.0;
            if (_lastCapture != null)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    ApplySecondaryBackdropCrop(_lastCapture, _lastStripW, _lastStripH);
                }), DispatcherPriority.Loaded);
            }
            EnsureRenderLoop();
        }

        private void HideSecondarySmooth()
        {
            _activeCategoryId = null;
            _secondaryOpen = false;
            _hoveredSecondaryIdx = -1;
            _targetSecSlideX = 14.0;
            _targetSecOpacity = 0.0;
            _targetSecBulgeAmp = 0.0;
            _targetSecFloatingPillOpacity = 0.0;
            _hoverBridge.Visibility = Visibility.Collapsed;
            EnsureRenderLoop();
        }

        private void CloseSecondaryFlyout()
        {
            _activeCategoryId = null;
            _secondaryOpen = false;
            _secOpacity = 0.0;
            _targetSecOpacity = 0.0;
            _secSlideX = 16.0;
            _targetSecSlideX = 16.0;
            _secondaryCapsule.Visibility = Visibility.Collapsed;
            _hoverBridge.Visibility = Visibility.Collapsed;
            ResetPrimaryTileStates();
        }

        private void OnAddItemClicked()
        {
            DockCategory cat = FindCategory(_activeCategoryId);
            if (cat == null) return;

            BeginModal();
            try
            {
                AddItemDialog dlg = new AddItemDialog(cat.Name);
                dlg.Owner = this;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                bool? ok = dlg.ShowDialog();
                if (ok == true && dlg.ResultItem != null)
                {
                    if (cat.Items == null) cat.Items = new List<DockItem>();
                    cat.Items.Add(dlg.ResultItem);
                    SaveConfigAndNotify();
                    PopulateSecondaryFlyout(cat);
                }
            }
            finally
            {
                EndModal();
            }
        }

        private void OnAddCategoryClicked()
        {
            BeginModal();
            try
            {
                AddCategoryDialog dlg = new AddCategoryDialog();
                dlg.Owner = this;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                bool? ok = dlg.ShowDialog();
                if (ok == true && dlg.ResultCategory != null)
                {
                    if (_config == null) _config = new DockConfig();
                    if (_config.Categories == null) _config.Categories = new List<DockCategory>();
                    _config.Categories.Add(dlg.ResultCategory);
                    SaveConfigAndNotify();
                    PopulatePrimaryRail();
                    OnPrimaryCategoryHover(dlg.ResultCategory, null);
                }
            }
            finally
            {
                EndModal();
            }
        }

        private ContextMenu CreateCategoryContextMenu(DockCategory cat)
        {
            ContextMenu cm = new ContextMenu();
            cm.Opened += delegate
            {
                _isContextMenuOpen = true;
                StopLiveBackdropStream();
                IntPtr hwnd = GetDockHandle();
                if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
            };
            cm.Closed += delegate
            {
                _isContextMenuOpen = false;
                ResumeAfterModalOrMenu();
            };

            if (!string.IsNullOrWhiteSpace(cat.DirectActionPath))
            {
                MenuItem openBin = new MenuItem { Header = "Open " + cat.Name };
                openBin.Click += delegate { LaunchDirectAction(cat.DirectActionPath); };
                cm.Items.Add(openBin);

                if (string.Equals(cat.Id, "recycle-bin", StringComparison.OrdinalIgnoreCase))
                {
                    MenuItem emptyBin = new MenuItem { Header = "Empty Recycle Bin" };
                    emptyBin.Click += delegate
                    {
                        BeginModal();
                        try { SHEmptyRecycleBin(GetDockHandle(), null, 0); }
                        finally { EndModal(); }
                    };
                    cm.Items.Add(emptyBin);
                }
                AddOpenManagerMenuItem(cm);
                return cm;
            }

            MenuItem addItem = new MenuItem { Header = "Add Item..." };
            addItem.Click += delegate
            {
                _activeCategoryId = cat.Id;
                OnAddItemClicked();
            };
            cm.Items.Add(addItem);

            MenuItem rename = new MenuItem { Header = "Rename" };
            rename.Click += delegate
            {
                BeginModal();
                try
                {
                    RenameDialog dlg = new RenameDialog(cat.Name);
                    dlg.Owner = this;
                    dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    if (dlg.ShowDialog() == true)
                    {
                        cat.Name = dlg.NewName;
                        SaveConfigAndNotify();
                        PopulatePrimaryRail();
                        OnPrimaryCategoryHover(cat, null);
                    }
                }
                finally
                {
                    EndModal();
                }
            };
            cm.Items.Add(rename);

            MenuItem remove = new MenuItem { Header = "Remove Section" };
            remove.Click += delegate
            {
                if (_config == null || _config.Categories == null || _config.Categories.Count <= 1)
                {
                    ShowOwnedMessage("Keep at least one section in the dock.", "Dockly", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                _config.Categories.Remove(cat);
                SaveConfigAndNotify();
                CloseSecondaryFlyout();
                PopulatePrimaryRail();
            };
            cm.Items.Add(remove);

            AddOpenManagerMenuItem(cm);
            return cm;
        }

        private void AddOpenManagerMenuItem(ContextMenu cm)
        {
            cm.Items.Add(new Separator());
            MenuItem openMgr = new MenuItem { Header = "Open Dock Manager..." };
            openMgr.Click += delegate
            {
                HideDockImmediate();
                if (OpenManagerRequested != null) OpenManagerRequested();
            };
            cm.Items.Add(openMgr);
        }

        private void SaveConfigAndNotify()
        {
            ConfigStore.Save(_config);
            if (ConfigMutated != null) ConfigMutated();
        }

        private ContextMenu CreateItemContextMenu(DockCategory cat, DockItem item)
        {
            ContextMenu cm = new ContextMenu();
            cm.Opened += delegate
            {
                _isContextMenuOpen = true;
                StopLiveBackdropStream();
                IntPtr hwnd = GetDockHandle();
                if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
            };
            cm.Closed += delegate
            {
                _isContextMenuOpen = false;
                ResumeAfterModalOrMenu();
            };

            MenuItem open = new MenuItem { Header = "Open" };
            open.Click += delegate { LaunchItem(item.Path); };
            cm.Items.Add(open);

            if (!string.IsNullOrWhiteSpace(item.Path) &&
                !IconExtractor.IsWebUrl(item.Path) &&
                !IconExtractor.IsUncPath(item.Path) &&
                item.Path.IndexOf('"') < 0 &&
                (File.Exists(item.Path) || Directory.Exists(item.Path)))
            {
                MenuItem openLoc = new MenuItem { Header = "Open File Location" };
                openLoc.Click += delegate
                {
                    try
                    {
                        using (Process p = Process.Start("explorer.exe", "/select,\"" + item.Path + "\"")) { }
                        HideDockImmediate();
                    }
                    catch { }
                };
                cm.Items.Add(openLoc);
            }

            MenuItem rename = new MenuItem { Header = "Rename" };
            rename.Click += delegate
            {
                BeginModal();
                try
                {
                    RenameDialog dlg = new RenameDialog(item.Name);
                    dlg.Owner = this;
                    dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    if (dlg.ShowDialog() == true)
                    {
                        item.Name = dlg.NewName;
                        SaveConfigAndNotify();
                        PopulateSecondaryFlyout(cat);
                    }
                }
                finally
                {
                    EndModal();
                }
            };
            cm.Items.Add(rename);

            if (cat != null && cat.Items != null && cat.Items.Contains(item))
            {
                MenuItem remove = new MenuItem { Header = "Remove from Dock" };
                remove.Click += delegate
                {
                    cat.Items.Remove(item);
                    SaveConfigAndNotify();
                    PopulateSecondaryFlyout(cat);
                };
                cm.Items.Add(remove);
            }

            return cm;
        }

        private void OnRecycleBinDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;

            List<string> cleanPaths = new List<string>(paths.Length);
            for (int i = 0; i < paths.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(paths[i]))
                {
                    cleanPaths.Add(paths[i].Trim());
                }
            }
            if (cleanPaths.Count == 0) return;

            // Safely send dropped files to Windows Recycle Bin (FOF_ALLOWUNDO, standard confirmation)
            string multiNull = string.Join("\0", cleanPaths.ToArray()) + "\0\0";
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
            {
                hwnd = GetDockHandle(),
                wFunc = FO_DELETE,
                pFrom = multiNull,
                fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOERRORUI)
            };
            BeginModal();
            try
            {
                SHFileOperation(ref op);
            }
            finally
            {
                EndModal();
            }
        }

        private void OnSecondaryDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Link;
                e.Handled = true;
            }
        }

        private void OnSecondaryDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            DockCategory cat = FindCategory(_activeCategoryId);
            if (cat == null) return;

            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;

            if (cat.Items == null) cat.Items = new List<DockItem>();
            foreach (string p in paths)
            {
                if (string.IsNullOrWhiteSpace(p) || IconExtractor.IsUncPath(p)) continue;
                cat.Items.Add(new DockItem
                {
                    Name = ConfigStore.CleanDisplayName(p),
                    Path = p.Trim()
                });
            }
            SaveConfigAndNotify();
            PopulateSecondaryFlyout(cat);
        }

        private void OnPrimaryDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Link;
                e.Handled = true;
            }
        }

        private void OnPrimaryDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;

            if (_config == null) _config = new DockConfig();
            if (_config.Categories == null) _config.Categories = new List<DockCategory>();

            DockCategory created = null;
            foreach (string p in paths)
            {
                if (string.IsNullOrWhiteSpace(p) || IconExtractor.IsUncPath(p)) continue;
                string cleanDir = p.Trim();
                if (Directory.Exists(cleanDir))
                {
                    created = new DockCategory
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Name = ConfigStore.CleanDisplayName(cleanDir),
                        Glyph = "\uE8F1",
                        AccentHex = "#38BDF8",
                        FolderPath = cleanDir
                    };
                    _config.Categories.Add(created);
                }
            }

            if (created != null)
            {
                SaveConfigAndNotify();
                PopulatePrimaryRail();
                OnPrimaryCategoryHover(created, null);
            }
        }

        private DockCategory FindCategory(string id)
        {
            if (string.IsNullOrEmpty(id) || _config == null || _config.Categories == null) return null;
            foreach (DockCategory c in _config.Categories)
            {
                if (c != null && string.Equals(c.Id, id, StringComparison.Ordinal)) return c;
            }
            return null;
        }

        private void EnsureRenderLoop()
        {
            if (_isModalOpen || _isContextMenuOpen)
            {
                StopRenderLoop();
                return;
            }
            if (_renderLoopHooked) return;
            _renderLoopHooked = true;
            _lastRenderTime = DateTime.UtcNow;
            CompositionTarget.Rendering += OnRenderFrame;
        }

        private void StopRenderLoop()
        {
            if (!_renderLoopHooked) return;
            _renderLoopHooked = false;
            CompositionTarget.Rendering -= OnRenderFrame;
        }

        private void OnRenderFrame(object sender, EventArgs e)
        {
            if (_isModalOpen || _isContextMenuOpen)
            {
                StopRenderLoop();
                return;
            }
            DateTime now = DateTime.UtcNow;
            double elapsedMs = (now - _lastRenderTime).TotalMilliseconds;
            if (elapsedMs < 15.0) return; // Clean 60 FPS lock prevents 144Hz DWM layered window choke
            double dt = elapsedMs / 1000.0;
            _lastRenderTime = now;
            if (dt < 0.001) dt = 0.016;
            else if (dt > 0.05) dt = 0.05;

            double enterRate = 1.0 - Math.Exp(-9.5 * dt);
            double exitRate = 1.0 - Math.Exp(-6.2 * dt);
            double slideRate = _isAnimatingOut ? exitRate : enterRate;
            double fast = 1.0 - Math.Exp(-14.0 * dt);
            double medium = 1.0 - Math.Exp(-11.0 * dt);
            double gentle = 1.0 - Math.Exp(-9.0 * dt);

            bool active = false;

            _dockSlideX += (_targetDockSlideX - _dockSlideX) * slideRate;
            _dockOpacity += (_targetDockOpacity - _dockOpacity) * slideRate;
            _priScaleX += (_targetPriScaleX - _priScaleX) * slideRate;

            double dropForceY = (_targetPriScaleY - _priScaleY) * 185.0;
            _priScaleYVel = (_priScaleYVel + dropForceY * dt) * Math.Exp(-14.5 * dt);
            _priScaleY += _priScaleYVel * dt;

            if (Math.Abs(_targetDockSlideX - _dockSlideX) > 0.1 ||
                Math.Abs(_targetDockOpacity - _dockOpacity) > 0.004 ||
                Math.Abs(_targetPriScaleX - _priScaleX) > 0.004 ||
                Math.Abs(_targetPriScaleY - _priScaleY) > 0.004 ||
                Math.Abs(_priScaleYVel) > 0.01)
            {
                active = true;
            }
            else
            {
                _dockSlideX = _targetDockSlideX;
                _dockOpacity = _targetDockOpacity;
                _priScaleX = _targetPriScaleX;
                _priScaleY = _targetPriScaleY;
                _priScaleYVel = 0.0;
            }

            if (_priTranslate != null) _priTranslate.X = _dockSlideX;
            if (_priDropScale != null)
            {
                _priDropScale.ScaleX = Math.Max(0.10, _priScaleX);
                _priDropScale.ScaleY = Math.Max(0.10, _priScaleY);
            }
            Opacity = Math.Max(0.0, Math.Min(1.0, _dockOpacity));

            // Secondary flyout smooth spring (glides gracefully out when exiting too)
            double secRate = _isAnimatingOut ? exitRate : medium;
            _secSlideX += (_targetSecSlideX - _secSlideX) * secRate;
            _secOpacity += (_targetSecOpacity - _secOpacity) * secRate;
            if (Math.Abs(_targetSecSlideX - _secSlideX) > 0.1 || Math.Abs(_targetSecOpacity - _secOpacity) > 0.004)
                active = true;
            else
            {
                _secSlideX = _targetSecSlideX;
                _secOpacity = _targetSecOpacity;
            }

            TranslateTransform secTt = _secondaryCapsule.RenderTransform as TranslateTransform;
            if (secTt != null) secTt.X = _secSlideX;
            _secondaryCapsule.Opacity = Math.Max(0.0, Math.Min(1.0, _secOpacity));
            if (!_secondaryOpen && _secOpacity <= 0.015 && _secondaryCapsule.Visibility == Visibility.Visible)
            {
                _secondaryCapsule.Visibility = Visibility.Collapsed;
            }

            _waveTime += dt;

            // Primary capsule living water waves + hover bulge spring
            _priBulgeY += (_targetPriBulgeY - _priBulgeY) * fast;
            _priBulgeAmp += (_targetPriBulgeAmp - _priBulgeAmp) * gentle;
            _primaryCapsule.RenderFrame(_waveTime, _priBulgeY, _priBulgeAmp, false);

            // Push live background pixels (~30 FPS stream) without GPU/CPU stall
            if (_liveBackdropEnabled && _isDockVisible && _hasNewLiveFrame)
            {
                byte[] frameBytes = null;
                int pxW = 0, pxH = 0, stride = 0;
                double dipW = 0.0, dipH = 0.0, avgLum = 0.5;
                lock (_liveFrameLock)
                {
                    if (_hasNewLiveFrame && _latestStripBytes != null)
                    {
                        frameBytes = _latestStripBytes;
                        pxW = _latestStripPxW;
                        pxH = _latestStripPxH;
                        stride = _latestStripStride;
                        dipW = _latestStripDipW;
                        dipH = _latestStripDipH;
                        avgLum = _latestAvgLum;
                        _hasNewLiveFrame = false;
                    }
                }
                if (frameBytes != null)
                {
                    bool nextLight = _isLightTheme ? (avgLum >= 0.40) : (avgLum >= 0.48);
                    if (nextLight != _isLightTheme)
                    {
                        ApplyAdaptiveTheme(nextLight);
                    }
                    PushLivePixelsToCapsules(frameBytes, pxW, pxH, stride, dipW, dipH, _isLightTheme);
                }
            }

            // Secondary capsule living water waves + hover bulge spring
            if (_secondaryCapsule.Visibility == Visibility.Visible)
            {
                _secBulgeY += (_targetSecBulgeY - _secBulgeY) * fast;
                _secBulgeAmp += (_targetSecBulgeAmp - _secBulgeAmp) * gentle;
                _secondaryCapsule.RenderFrame(_waveTime + 1.65, _secBulgeY, _secBulgeAmp, false);
            }

            // Primary icons: damped harmonic spring magnification + water buoyancy
            const double stiffness = 210.0;
            const double damping = 18.0;
            foreach (PrimaryTileRefs t in _primaryTiles)
            {
                double accel = stiffness * (t.TargetScale - t.CurrentScale) - damping * t.ScaleVelocity;
                t.ScaleVelocity += accel * dt;
                t.CurrentScale += t.ScaleVelocity * dt;
                if (t.CurrentScale < 0.70) t.CurrentScale = 0.70;

                t.CurrentOpacity += (t.TargetOpacity - t.CurrentOpacity) * medium;
                t.CurrentHaloOpacity += (t.TargetHaloOpacity - t.CurrentHaloOpacity) * medium;
                double targetFloat = t.IsHovered ? 0.15 : 1.0;
                t.CurrentFloatFactor += (targetFloat - t.CurrentFloatFactor) * gentle;

                double buoyY = Math.Sin(_waveTime * 1.60 - t.FloatPhase) * 2.0 * t.CurrentFloatFactor;
                double buoyX = 0.0;
                double buoyRot = Math.Sin(_waveTime * 1.25 - t.FloatPhase) * 1.1 * t.CurrentFloatFactor;
                double hoverLift = t.IsHovered ? -2.2 : 0.0;

                bool isDraggedPri = _isDraggingTile && _draggedPrimaryRef == t;
                t.Scale.ScaleX = t.CurrentScale;
                t.Scale.ScaleY = t.CurrentScale;
                t.FloatRotate.Angle = isDraggedPri ? 0.0 : buoyRot;
                t.FloatOffset.X = buoyX;
                if (!isDraggedPri) t.FloatOffset.Y = buoyY + hoverLift;
                t.TileHitBox.Opacity = Math.Max(0.0, Math.Min(1.0, t.CurrentOpacity));
                t.LensHalo.Opacity = Math.Max(0.0, Math.Min(1.0, t.CurrentHaloOpacity));
            }

            // Secondary icons: smooth magnification wave (1.30x hovered, 1.10x neighbors) + subtle buoyancy
            foreach (SecondaryTileRefs sRef in _secondaryTiles)
            {
                bool isHov = sRef.Index == _hoveredSecondaryIdx;
                double accel = stiffness * (sRef.TargetScale - sRef.CurrentScale) - damping * sRef.ScaleVelocity;
                sRef.ScaleVelocity += accel * dt;
                sRef.CurrentScale += sRef.ScaleVelocity * dt;
                if (sRef.CurrentScale < 0.75) sRef.CurrentScale = 0.75;

                double targetFloat = isHov ? 0.15 : 1.0;
                sRef.CurrentFloatFactor += (targetFloat - sRef.CurrentFloatFactor) * gentle;

                double buoyY = Math.Sin(_waveTime * 1.60 - sRef.FloatPhase) * 1.6 * sRef.CurrentFloatFactor;
                double buoyRot = Math.Sin(_waveTime * 1.25 - sRef.FloatPhase) * 0.9 * sRef.CurrentFloatFactor;
                double liftY = isHov ? -1.5 : 0.0;

                bool isDraggedSec = _isDraggingTile && _draggedSecondaryRef == sRef;
                sRef.IconScale.ScaleX = sRef.CurrentScale;
                sRef.IconScale.ScaleY = sRef.CurrentScale;
                sRef.FloatRotate.Angle = isDraggedSec ? 0.0 : buoyRot;
                if (!isDraggedSec) sRef.FloatOffset.Y = buoyY + liftY;
            }

            // Shared unclipped floating hover pill spring
            _floatingPillY += (_targetFloatingPillY - _floatingPillY) * fast;
            _floatingPillX += (_targetFloatingPillX - _floatingPillX) * ( _isAnimatingOut ? exitRate : fast );
            _floatingPillOpacity += (_targetFloatingPillOpacity - _floatingPillOpacity) * (_isAnimatingOut ? exitRate : gentle);
            _floatingPillTransform.X = _floatingPillX;
            _floatingPillTransform.Y = _floatingPillY;
            _floatingPill.Opacity = Math.Max(0.0, Math.Min(1.0, _floatingPillOpacity));

            if (_secFloatingPill != null && _secFloatingPillTransform != null)
            {
                _secFloatingPillY += (_targetSecFloatingPillY - _secFloatingPillY) * fast;
                _secFloatingPillX += (_targetSecFloatingPillX - _secFloatingPillX) * (_isAnimatingOut ? exitRate : fast);
                _secFloatingPillOpacity += (_targetSecFloatingPillOpacity - _secFloatingPillOpacity) * (_isAnimatingOut ? exitRate : gentle);
                _secFloatingPillTransform.X = _secFloatingPillX;
                _secFloatingPillTransform.Y = _secFloatingPillY;
                _secFloatingPill.Opacity = Math.Max(0.0, Math.Min(1.0, _secFloatingPillOpacity));
            }

            // Wait for graceful droplet-shrink & fade-out to finish cleanly before hiding window
            if (_isAnimatingOut && _dockOpacity <= 0.015)
            {
                _isAnimatingOut = false;
                _isDockVisible = false;
                StopLiveBackdropStream();
                Hide();
                CloseSecondaryFlyout();
                StopRenderLoop();
                return;
            }

            // Keep continuous liquid wave alive while dock is visible; stop completely when hidden
            if (_isDockVisible && !_isAnimatingOut)
            {
                active = true;
            }

            if (!active && !_isDockVisible)
            {
                StopRenderLoop();
            }
        }

        private bool IsFullscreenAppActive(int screenW, int screenH)
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == GetDockHandle()) return false;

                System.Text.StringBuilder cls = new System.Text.StringBuilder(64);
                if (GetClassName(fg, cls, cls.Capacity) > 0)
                {
                    string clsName = cls.ToString();
                    if (string.Equals(clsName, "Progman", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(clsName, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(clsName, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(clsName, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }

                IntPtr fgMon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
                IntPtr dockHandle = GetDockHandle();
                IntPtr dockMon = dockHandle != IntPtr.Zero
                    ? MonitorFromWindow(dockHandle, MONITOR_DEFAULTTONEAREST)
                    : IntPtr.Zero;
                if (dockMon == IntPtr.Zero)
                {
                    dockMon = MonitorFromPoint(new POINT { X = Math.Max(0, screenW - 2), Y = Math.Max(0, screenH / 2) }, MONITOR_DEFAULTTONEAREST);
                }
                if (fgMon == IntPtr.Zero || fgMon != dockMon) return false;

                int quns;
                if (SHQueryUserNotificationState(out quns) == 0)
                {
                    // Only QUNS_RUNNING_D3D_FULL_SCREEN (3) and QUNS_PRESENTATION_MODE (4) suppress on the same monitor
                    if (quns == 3 || quns == 4) return true;
                }

                // Skip standard titled windows (e.g. maximized desktop apps with WS_CAPTION)
                if ((GetWindowLong(fg, -16) & 0x00C00000) == 0x00C00000)
                {
                    return false;
                }

                MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                RECT wr;
                if (GetMonitorInfo(fgMon, ref mi) && GetWindowRect(fg, out wr))
                {
                    return wr.Left <= mi.rcMonitor.Left &&
                           wr.Top <= mi.rcMonitor.Top &&
                           wr.Right >= mi.rcMonitor.Right &&
                           wr.Bottom >= mi.rcMonitor.Bottom;
                }
            }
            catch
            {
            }
            return false;
        }

        private void OnCursorTimerTick(object sender, EventArgs e)
        {
            if (!_dockEnabled || _isModalOpen || _isContextMenuOpen || _isClosed) return;

            POINT pt;
            if (!GetCursorPos(out pt)) return;

            int screenW = GetSystemMetrics(SM_CXSCREEN);
            int screenH = GetSystemMetrics(SM_CYSCREEN);
            if (screenW <= 0 || screenH <= 0)
            {
                System.Drawing.Rectangle b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                screenW = b.Right;
                screenH = b.Bottom;
            }

            if (!_isDockVisible)
            {
                int desiredMs = (pt.X < screenW - 120 || pt.X > screenW + 120) ? 100 : 18;
                if (_cursorTimer != null && Math.Abs(_cursorTimer.Interval.TotalMilliseconds - desiredMs) > 1.0)
                {
                    _cursorTimer.Interval = TimeSpan.FromMilliseconds(desiredMs);
                }
            }
            else if (_cursorTimer != null && Math.Abs(_cursorTimer.Interval.TotalMilliseconds - 16.0) > 1.0)
            {
                _cursorTimer.Interval = TimeSpan.FromMilliseconds(16);
            }

            double minY, maxY;
            GetPrimaryTriggerBounds(screenH, out minY, out maxY);

            if (!_isDockVisible)
            {
                if (pt.X >= screenW - 6 && pt.X <= screenW && pt.Y >= minY && pt.Y <= maxY)
                {
                    if (IsFullscreenAppActive(screenW, screenH)) return;
                    ShowDockAnimated();
                }
                return;
            }

            if (_isAnimatingOut)
            {
                if (IsPointOverDock(pt, screenW, minY, maxY))
                {
                    ShowDockAnimated();
                }
                return;
            }
            if (_isDraggingTile) return;

            bool inside = IsPointOverDock(pt, screenW, minY, maxY);
            if (inside)
            {
                if (_outsideSince.HasValue && _outsideSince.Value > DateTime.UtcNow)
                {
                    POINT cur;
                    if (GetCursorPos(out cur) && cur.X >= screenW - 6 && cur.X <= screenW)
                    {
                        _outsideSince = null;
                    }
                    return;
                }
                _outsideSince = null;
            }
            else
            {
                if (!_outsideSince.HasValue)
                {
                    _outsideSince = DateTime.UtcNow;
                }
                else if (_outsideSince.Value <= DateTime.UtcNow &&
                         (DateTime.UtcNow - _outsideSince.Value).TotalMilliseconds >= 340)
                {
                    HideDockAnimated();
                }
            }
        }

        private void GetPrimaryTriggerBounds(int screenH, out double minY, out double maxY)
        {
            double dpiY = (SystemParameters.PrimaryScreenHeight > 0 && screenH > 0)
                ? (screenH / SystemParameters.PrimaryScreenHeight)
                : 1.0;
            try
            {
                PresentationSource src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    double m22 = src.CompositionTarget.TransformToDevice.M22;
                    if (m22 > 0.1) dpiY = m22;
                }
            }
            catch { }

            double hDip = _primaryCapsule != null && _primaryCapsule.ActualHeight > 60.0
                ? _primaryCapsule.ActualHeight
                : Math.Max(220.0, ((_config != null && _config.Categories != null) ? _config.Categories.Count : 4) * 64.0 + 84.0);
            double hPx = hDip * dpiY;
            double half = hPx * 0.5 + 34.0 * dpiY;
            Rect wa = SystemParameters.WorkArea;
            double waTopPx = wa.Top * dpiY;
            double waBotPx = wa.Bottom > wa.Top ? wa.Bottom * dpiY : screenH;
            double center = (waTopPx + waBotPx) * 0.5;
            double marginPx = 70.0 * dpiY;
            minY = Math.Max(waTopPx + marginPx, center - half);
            maxY = Math.Min(waBotPx - marginPx, center + half);
            if (maxY < minY)
            {
                double mid = center;
                minY = Math.Max(0, mid - 40.0 * dpiY);
                maxY = Math.Min(screenH, mid + 40.0 * dpiY);
            }
        }

        private bool IsPointOverDock(POINT screenPt, int screenW, double minY, double maxY)
        {
            if (screenPt.X >= screenW - 10 && screenPt.X <= screenW &&
                screenPt.Y >= minY - 40.0 && screenPt.Y <= maxY + 40.0)
                return true;

            try
            {
                PresentationSource src = PresentationSource.FromVisual(this);
                if (src == null || src.CompositionTarget == null) return false;

                Point dipPt = PointFromScreen(new Point(screenPt.X, screenPt.Y));
                double pad = 16.0;
                if (IsInsideElement(dipPt, _primaryCapsule, pad)) return true;
                if (_secondaryCapsule.Visibility == Visibility.Visible)
                {
                    if (IsInsideElement(dipPt, _secondaryCapsule, pad)) return true;
                    if (IsInsideElement(dipPt, _hoverBridge, pad)) return true;
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        private bool IsInsideElement(Point windowDipPt, FrameworkElement el, double pad)
        {
            if (el == null || el.Visibility != Visibility.Visible || el.ActualWidth <= 0 || el.ActualHeight <= 0)
                return false;

            try
            {
                Point topLeft = el.TransformToAncestor(this).Transform(new Point(0, 0));
                Rect r = new Rect(
                    topLeft.X - pad,
                    topLeft.Y - pad,
                    el.ActualWidth + pad * 2,
                    el.ActualHeight + pad * 2);
                return r.Contains(windowDipPt);
            }
            catch
            {
                return false;
            }
        }

        private void RefreshLiveBackdropAndTheme()
        {
            double stripDipW = Width;
            double stripDipH = Height;
            double logicalW = SystemParameters.PrimaryScreenWidth;
            double logicalH = SystemParameters.PrimaryScreenHeight;
            if (logicalW <= 0) logicalW = 1536;
            if (logicalH <= 0) logicalH = 864;

            BackdropCaptureResult cap = BackdropHelper.CaptureSharpStripForWindow(
                Left, Top, stripDipW, stripDipH, logicalW, logicalH);
            if (cap == null)
            {
                int physW, physH;
                BackdropHelper.GetPhysicalScreenSize(out physW, out physH);
                string dir = Path.GetDirectoryName(typeof(MainWindow).Assembly.Location);
                if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
                cap = BackdropHelper.LoadWallpaperStrip(
                    Path.Combine(dir, "wallpaper_1080p.png"),
                    (int)Math.Ceiling(stripDipW * (physW / logicalW)),
                    (int)Math.Ceiling(stripDipH * (physH / logicalH)),
                    physW, physH);
            }
            if (cap == null) return;

            _lastCapture = cap;
            _lastStripW = stripDipW;
            _lastStripH = stripDipH;

            ApplyAdaptiveTheme(cap.IsLightTheme);
            Dispatcher.BeginInvoke(new Action(delegate
            {
                ApplyBackdropCrops(cap, stripDipW, stripDipH);
            }), DispatcherPriority.Loaded);
        }

        private void ApplyBackdropCrops(BackdropCaptureResult cap, double stripW, double stripH)
        {
            if (cap == null) return;
            try
            {
                if (_primaryCapsule.ActualWidth > 0 && _primaryCapsule.ActualHeight > 0)
                {
                    double priW = _primaryCapsule.ActualWidth;
                    double priH = _primaryCapsule.ActualHeight;
                    double priX = Math.Max(0.0, Width - 4.0 - priW);
                    double priY = Math.Max(0.0, (Height - priH) * 0.5);
                    _primaryCapsule.SetBackdropData(
                        cap, stripW, stripH,
                        new Rect(priX, priY, priW, priH));
                    _primaryCapsule.RenderFrame(_waveTime, _priBulgeY, _priBulgeAmp, true);
                }
                ApplySecondaryBackdropCrop(cap, stripW, stripH);
            }
            catch { }
        }

        public bool IsLiveBackdropEnabled
        {
            get { return _liveBackdropEnabled; }
        }

        public void SetLiveBackdropEnabled(bool enabled)
        {
            _liveBackdropEnabled = enabled;
            ApplyCaptureAffinity();
            if (!enabled)
            {
                StopLiveBackdropStream();
            }
            else if (_isDockVisible && !_isAnimatingOut)
            {
                StartLiveBackdropStream();
            }
        }

        private void ApplyCaptureAffinity()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    SetWindowDisplayAffinity(hwnd, _liveBackdropEnabled ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
                }
            }
            catch { }
        }

        private void UpdateCaptureBounds()
        {
            double stripDipW = Width;
            double stripDipH = Height;
            double logicalW = SystemParameters.PrimaryScreenWidth;
            double logicalH = SystemParameters.PrimaryScreenHeight;
            if (logicalW <= 0) logicalW = 1536;
            if (logicalH <= 0) logicalH = 864;

            int physW, physH;
            BackdropHelper.GetPhysicalScreenSize(out physW, out physH);
            double scaleX = physW / logicalW;
            double scaleY = physH / logicalH;

            int xPx = Math.Max(0, Math.Min(physW - 8, (int)Math.Round(Left * scaleX)));
            int yPx = Math.Max(0, Math.Min(physH - 8, (int)Math.Round(Top * scaleY)));
            int wPx = Math.Max(8, Math.Min(physW - xPx, (int)Math.Round(stripDipW * scaleX)));
            int hPx = Math.Max(8, Math.Min(physH - yPx, (int)Math.Round(stripDipH * scaleY)));

            lock (_liveFrameLock)
            {
                _capXPx = xPx;
                _capYPx = yPx;
                _capWPx = wPx;
                _capHPx = hPx;
                _capDipW = stripDipW;
                _capDipH = stripDipH;
            }
        }

        private void StartLiveBackdropStream()
        {
            if (!_liveBackdropEnabled || _isClosed) return;
            UpdateCaptureBounds();
            if (_liveCapturer == null)
            {
                _liveCapturer = new LiveScreenStripCapturer();
            }
            if (_captureThread == null)
            {
                _captureStopRequested = false;
                _captureThread = new Thread(LiveCaptureLoop)
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = "EdgeDock_LiveBackdrop"
                };
                _captureThread.Start();
            }
            try { _captureGate.Set(); } catch (ObjectDisposedException) { }
        }

        private void StopLiveBackdropStream()
        {
            if (_isClosed) return;
            try { _captureGate.Reset(); } catch (ObjectDisposedException) { }
        }

        private void LiveCaptureLoop()
        {
            while (!_captureStopRequested && !_isClosed)
            {
                try
                {
                    _captureGate.Wait();
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    break;
                }
                if (_captureStopRequested || _isClosed) break;

                int xPx, yPx, wPx, hPx;
                double dipW, dipH;
                lock (_liveFrameLock)
                {
                    xPx = _capXPx;
                    yPx = _capYPx;
                    wPx = _capWPx;
                    hPx = _capHPx;
                    dipW = _capDipW;
                    dipH = _capDipH;
                }

                LiveScreenStripCapturer cap = _liveCapturer;
                if (cap != null && wPx > 4 && hPx > 4)
                {
                    byte[] px;
                    int stride;
                    double avgLum;
                    try
                    {
                        if (cap.CaptureRegion(xPx, yPx, wPx, hPx, out px, out stride, out avgLum))
                        {
                            lock (_liveFrameLock)
                            {
                                _latestStripBytes = px;
                                _latestStripPxW = wPx;
                                _latestStripPxH = hPx;
                                _latestStripStride = stride;
                                _latestStripDipW = dipW;
                                _latestStripDipH = dipH;
                                _latestAvgLum = avgLum;
                                _hasNewLiveFrame = true;
                            }
                        }
                    }
                    catch { }
                }

                Thread.Sleep(33);
            }
        }

        private void PushLivePixelsToCapsules(
            byte[] stripBgra,
            int pxW,
            int pxH,
            int stride,
            double stripW,
            double stripH,
            bool isLight)
        {
            try
            {
                double priW = _primaryCapsule.ActualWidth > 0 ? _primaryCapsule.ActualWidth : _primaryCapsule.Width;
                double priH = _primaryCapsule.ActualHeight;
                double priX = Math.Max(0.0, Width - 4.0 - priW);
                if (priW > 0 && priH > 0)
                {
                    double priY = Math.Max(0.0, (Height - priH) * 0.5);
                    _primaryCapsule.UpdateLiveBackdropPixels(
                        stripBgra, pxW, pxH, stride, stripW, stripH,
                        new Rect(priX, priY, priW, priH), isLight);
                }

                if (_secondaryCapsule.Visibility == Visibility.Visible &&
                    _secondaryCapsule.ActualWidth > 0 && _secondaryCapsule.ActualHeight > 0)
                {
                    double secW = _secondaryCapsule.ActualWidth;
                    double secH = _secondaryCapsule.ActualHeight;
                    double secX = Math.Max(0.0, priX - 2.0 - secW);
                    double secY = Math.Max(0.0, (Height - secH) * 0.5);
                    _secondaryCapsule.UpdateLiveBackdropPixels(
                        stripBgra, pxW, pxH, stride, stripW, stripH,
                        new Rect(secX, secY, secW, secH), isLight);
                }
            }
            catch { }
        }

        private void ApplySecondaryBackdropCrop(BackdropCaptureResult cap, double stripW, double stripH)
        {
            try
            {
                if (_secondaryCapsule.Visibility == Visibility.Visible &&
                    _secondaryCapsule.ActualWidth > 0 && _secondaryCapsule.ActualHeight > 0)
                {
                    if (_liveBackdropEnabled)
                    {
                        byte[] frameBytes = null;
                        int pxW = 0, pxH = 0, stride = 0;
                        double dipW = 0.0, dipH = 0.0;
                        lock (_liveFrameLock)
                        {
                            if (_latestStripBytes != null)
                            {
                                frameBytes = _latestStripBytes;
                                pxW = _latestStripPxW;
                                pxH = _latestStripPxH;
                                stride = _latestStripStride;
                                dipW = _latestStripDipW;
                                dipH = _latestStripDipH;
                            }
                        }
                        if (frameBytes != null && dipW > 0 && dipH > 0)
                        {
                            double priW = _primaryCapsule.ActualWidth > 0 ? _primaryCapsule.ActualWidth : _primaryCapsule.Width;
                            double priX = Math.Max(0.0, Width - 4.0 - priW);
                            double secW = _secondaryCapsule.ActualWidth;
                            double secH = _secondaryCapsule.ActualHeight;
                            double secX = Math.Max(0.0, priX - 2.0 - secW);
                            double secY = Math.Max(0.0, (Height - secH) * 0.5);
                            _secondaryCapsule.UpdateLiveBackdropPixels(
                                frameBytes, pxW, pxH, stride, dipW, dipH,
                                new Rect(secX, secY, secW, secH), _isLightTheme);
                            return;
                        }
                    }

                    if (cap == null) return;
                    double pW = _primaryCapsule.ActualWidth > 0 ? _primaryCapsule.ActualWidth : 96.0;
                    double pX = Math.Max(0.0, Width - 4.0 - pW);
                    double sW = _secondaryCapsule.ActualWidth;
                    double sH = _secondaryCapsule.ActualHeight;
                    double sX = Math.Max(0.0, pX - 2.0 - sW);
                    double sY = Math.Max(0.0, (Height - sH) * 0.5);
                    _secondaryCapsule.SetBackdropData(
                        cap, stripW, stripH,
                        new Rect(sX, sY, sW, sH));
                }
            }
            catch { }
        }

        private void ShowDockAnimated()
        {
            PositionWindow();
            RefreshLiveBackdropAndTheme();
            StartLiveBackdropStream();

            _outsideSince = null;
            _isAnimatingOut = false;
            _isDockVisible = true;

            ResetPrimaryTileStates();
            _secondaryOpen = false;
            _secondaryCapsule.Visibility = Visibility.Collapsed;
            _hoverBridge.Visibility = Visibility.Collapsed;

            _priScaleX = 0.24;
            _targetPriScaleX = 1.0;
            _priScaleY = 0.14;
            _targetPriScaleY = 1.0;
            _priScaleYVel = 0.0;
            _dockSlideX = 16.0;
            _targetDockSlideX = 0.0;
            _dockOpacity = 0.15;
            _targetDockOpacity = 1.0;
            Opacity = 0.0;

            if (!IsVisible)
            {
                Show();
            }
            else
            {
                Visibility = Visibility.Visible;
            }

            IntPtr hwnd = GetDockHandle();
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            EnsureRenderLoop();
        }

        private void HideDockAnimated()
        {
            if (!_isDockVisible || _isAnimatingOut) return;
            _isAnimatingOut = true;
            _targetDockOpacity = 0.0;
            _targetDockSlideX = 28.0;
            _targetPriScaleX = 0.24;
            _targetPriScaleY = 0.14;
            _targetSecOpacity = 0.0;
            _targetSecSlideX = 38.0;
            _targetPriBulgeAmp = 0.0;
            _targetSecBulgeAmp = 0.0;
            _targetFloatingPillOpacity = 0.0;
            _targetFloatingPillX = 16.0;
            foreach (PrimaryTileRefs t in _primaryTiles)
            {
                t.IsHovered = false;
                t.TargetScale = 1.0;
                t.TargetHaloOpacity = 0.0;
            }
            ClearSecondaryHover();
            EnsureRenderLoop();
        }

        private void HideDockImmediate()
        {
            CancelTileDrag();
            _isAnimatingOut = false;
            _isDockVisible = false;
            StopLiveBackdropStream();
            _outsideSince = null;
            _dockOpacity = 0.0;
            _targetDockOpacity = 0.0;
            Opacity = 0.0;
            Hide();
            CloseSecondaryFlyout();
            StopRenderLoop();
        }

        public void RenderPreviewToPng(string outPath)
        {
            _cursorTimer.Stop();
            StopRenderLoop();

            int mockW = 540;
            int mockH = 850;
            string dir = Path.GetDirectoryName(typeof(MainWindow).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            string wpPath = Path.Combine(dir, "wallpaper_1080p.png");

            BackdropCaptureResult mockBackdrop = BackdropHelper.LoadWallpaperStrip(wpPath, mockW, mockH, 1536, 864);
            ApplyAdaptiveTheme(mockBackdrop != null ? mockBackdrop.IsLightTheme : true);

            Visibility = Visibility.Visible;
            Opacity = 1.0;
            _isDockVisible = true;
            _dockSlideX = 0.0;
            _secSlideX = 0.0;
            _secOpacity = 1.0;

            if (_priTranslate != null) _priTranslate.X = 0.0;
            if (_priDropScale != null)
            {
                _priDropScale.ScaleX = 1.0;
                _priDropScale.ScaleY = 1.0;
            }
            TranslateTransform secTt = _secondaryCapsule.RenderTransform as TranslateTransform;
            if (secTt != null) secTt.X = 0;

            if (_config != null && _config.Categories != null && _config.Categories.Count > 0 && _config.Categories[0] != null)
            {
                DockCategory active = _config.Categories[0];
                _activeCategoryId = active.Id;
                _hoveredPrimaryId = active.Id;
                PopulateSecondaryFlyout(active);
                _secondaryCapsule.Visibility = Visibility.Visible;
                _secondaryCapsule.Opacity = 1.0;
                _hoverBridge.Visibility = Visibility.Visible;

                for (int i = 0; i < _primaryTiles.Count; i++)
                {
                    PrimaryTileRefs t = _primaryTiles[i];
                    bool isHovered = string.Equals(t.Category.Id, active.Id, StringComparison.Ordinal);
                    bool isNeighbor = (i == 1);
                    double s = isHovered ? 1.32 : (isNeighbor ? 1.05 : 0.88);
                    t.Scale.ScaleX = s;
                    t.Scale.ScaleY = s;
                    t.FloatRotate.Angle = isHovered ? 0.0 : Math.Sin(1.4 * 1.1 + t.FloatPhase) * 2.1;
                    t.FloatOffset.Y = isHovered ? -2.0 : Math.Sin(1.4 * 1.35 + t.FloatPhase) * 2.2;
                    t.TileHitBox.Opacity = isHovered ? 1.0 : 0.45;
                    t.LensHalo.Opacity = isHovered ? 1.0 : 0.0;
                }
                // Preview secondary hover magnification on item #2 with zero white box
                for (int k = 0; k < _secondaryTiles.Count; k++)
                {
                    SecondaryTileRefs st = _secondaryTiles[k];
                    double ss = k == 2 ? 1.30 : (Math.Abs(k - 2) == 1 ? 1.10 : 1.0);
                    st.IconScale.ScaleX = ss;
                    st.IconScale.ScaleY = ss;
                    if (k != 2)
                    {
                        st.FloatRotate.Angle = Math.Sin(3.1 * 1.12 + st.FloatPhase) * 1.4;
                        st.FloatOffset.Y = Math.Sin(3.1 * 1.4 + st.FloatPhase) * 1.7;
                    }
                }
                _floatingPillText.Text = active.Name;
                _floatingPill.Opacity = 1.0;
            }

            Grid backdrop = new Grid
            {
                Width = mockW,
                Height = mockH
            };

            if (mockBackdrop != null && mockBackdrop.BackdropBitmap != null)
            {
                backdrop.Background = new ImageBrush(mockBackdrop.BackdropBitmap) { Stretch = Stretch.Fill };
            }
            else
            {
                backdrop.Background = new LinearGradientBrush(Color.FromRgb(166, 212, 245), Color.FromRgb(246, 224, 198), 45.0);
            }

            _rootGrid.Children.Remove(_dockContainer);
            backdrop.Children.Add(_dockContainer);
            try
            {
                backdrop.Measure(new Size(backdrop.Width, backdrop.Height));
                backdrop.Arrange(new Rect(0, 0, backdrop.Width, backdrop.Height));
                backdrop.UpdateLayout();

                double priY = 46.0;
                if (_primaryTiles.Count > 0 && _primaryCapsule.ActualHeight > 0)
                {
                    try
                    {
                        Point p = _primaryTiles[0].SlotGrid.TransformToAncestor(_primaryCapsule).Transform(
                            new Point(0, _primaryTiles[0].SlotGrid.ActualHeight * 0.5));
                        priY = p.Y;
                        _floatingPillTransform.X = 0.0;
                        _floatingPillTransform.Y = priY;
                    }
                    catch { }
                }

                try
                {
                    if (mockBackdrop != null)
                    {
                        Point pp = _primaryCapsule.TransformToAncestor(backdrop).Transform(new Point(0, 0));
                        _primaryCapsule.SetBackdropData(
                            mockBackdrop, mockW, mockH,
                            new Rect(pp.X, pp.Y, _primaryCapsule.ActualWidth, _primaryCapsule.ActualHeight));

                        Point sp = _secondaryCapsule.TransformToAncestor(backdrop).Transform(new Point(0, 0));
                        _secondaryCapsule.SetBackdropData(
                            mockBackdrop, mockW, mockH,
                            new Rect(sp.X, sp.Y, _secondaryCapsule.ActualWidth, _secondaryCapsule.ActualHeight));
                    }

                    // Render live waving crystal water droplets!
                    _primaryCapsule.RenderFrame(1.4, priY, 6.0, true);
                    if (_secondaryCapsule.ActualHeight > 0)
                    {
                        double secY = 140.0;
                        if (_secondaryTiles.Count > 2)
                        {
                            Point sp2 = _secondaryTiles[2].Card.TransformToAncestor(_secondaryCapsule).Transform(
                                new Point(0, _secondaryTiles[2].Card.ActualHeight * 0.5));
                            secY = sp2.Y;
                        }
                        _secondaryCapsule.RenderFrame(3.1, secY, 4.5, true);
                    }
                }
                catch { }

                backdrop.UpdateLayout();

                int pxW = (int)(backdrop.Width * 2);
                int pxH = (int)(backdrop.Height * 2);
                RenderTargetBitmap rtb = new RenderTargetBitmap(pxW, pxH, 192, 192, PixelFormats.Pbgra32);
                rtb.Render(backdrop);

                PngBitmapEncoder encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                {
                    encoder.Save(fs);
                }
            }
            finally
            {
                if (backdrop.Children.Contains(_dockContainer)) backdrop.Children.Remove(_dockContainer);
                if (!_rootGrid.Children.Contains(_dockContainer)) _rootGrid.Children.Add(_dockContainer);
                if (!_isClosed && _cursorTimer != null) _cursorTimer.Start();
            }
        }
    }
}
