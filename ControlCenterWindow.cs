using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace EdgeDock
{
    public class ControlCenterWindow : Window
    {
        private readonly bool _showOrbTab;
        private readonly string _appTitle;
        private readonly Func<bool> _getStartupEnabled;
        private readonly Func<bool, bool> _setStartupEnabled;
        private readonly Func<bool> _getContextMenuEnabled;
        private readonly Action<bool> _setContextMenuEnabled;
        private readonly Action _onConfigSaved;
        private readonly Action _onShowDock;
        private readonly Func<bool> _getDockEnabled;
        private readonly Action<bool> _setDockEnabled;

        private DockConfig _config;
        private string _selectedCategoryId;
        private string _editingCategoryId;
        private bool _isOrbTabSelected;
        private bool _suppressToggleEvents;
        private bool _isModalOpen;
        private bool _pendingRefresh;

        // Palette constants (Gemini / Antigravity clean minimal obsidian aesthetic)
        private static readonly Color ColBaseBg = Color.FromRgb(0x0E, 0x0F, 0x13);
        private static readonly Color ColBarBg = Color.FromRgb(0x0E, 0x0F, 0x13);
        private static readonly Color ColBarBorder = Color.FromRgb(0x1E, 0x20, 0x28);
        private static readonly Color ColCardBg = Color.FromRgb(0x17, 0x18, 0x1E);
        private static readonly Color ColCardBorder = Color.FromRgb(0x24, 0x26, 0x30);
        private static readonly Color ColSubCardBg = Color.FromRgb(0x14, 0x15, 0x1B);
        private static readonly Color ColInputBg = Color.FromRgb(0x1F, 0x21, 0x2A);
        private static readonly Color ColInputBorder = Color.FromRgb(0x2D, 0x30, 0x3D);
        private static readonly Color ColRowSelectedBg = Color.FromRgb(0x22, 0x26, 0x34);
        private static readonly Color ColRowHoverBg = Color.FromRgb(0x20, 0x23, 0x2E);
        private static readonly Color ColAccent = Color.FromRgb(0x4E, 0x8D, 0xF5);
        private static readonly Color ColAccentHover = Color.FromRgb(0x6B, 0xA1, 0xFA);
        private static readonly Color ColTextPrimary = Color.FromRgb(0xE8, 0xEA, 0xED);
        private static readonly Color ColTextMuted = Color.FromRgb(0x9A, 0xA0, 0xA6);
        private static readonly Color ColDangerHover = Color.FromRgb(0xC4, 0x2B, 0x1C);

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons");

        private readonly Dictionary<string, BitmapSource> _imageCache =
            new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        // Chrome & Tabs
        private Border _rootBorder;
        private Button _dockTabBtn;
        private Border _dockTabIndicator;
        private TextBlock _dockTabText;
        private Button _orbTabBtn;
        private Border _orbTabIndicator;
        private TextBlock _orbTabText;
        private Grid _dockContentHost;
        private Grid _orbContentHost;

        // Left Column (Main Categories)
        private TextBlock _catCountLabel;
        private StackPanel _categoriesListPanel;
        private TextBlock _catFormHeader;
        private Border _catIconPreviewBox;
        private string _catFormCustomIconPath;
        private TextBox _catNameBox;
        private TextBox _catFolderBox;
        private Button _catSubmitBtn;
        private Button _catCancelBtn;

        // Right Column (Sub-Items)
        private Border _rightCard;
        private Border _selectedCatIconHost;
        private TextBlock _selectedCatHeaderText;
        private Border _linkedFolderBadge;
        private Button _openFolderHeaderBtn;
        private Button _addItemHeaderBtn;
        private WrapPanel _subItemsGridPanel;
        private StackPanel _subItemsListPanel;
        private Border _subItemFormCard;
        private TextBlock _subItemFormHeader;
        private Border _directActionNotice;
        private TextBox _itemNameBox;
        private TextBox _itemPathBox;
        private Border _itemIconPreviewBox;
        private Button _itemIconClearBtn;
        private string _itemFormCustomIconPath;

        // Footer
        private readonly Dictionary<string, Button> _themeButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private CheckBox _dockActiveCheckBox;
        private CheckBox _startupCheckBox;
        private CheckBox _contextMenuCheckBox;

        public ControlCenterWindow(
            bool showOrbTab,
            string appTitle,
            Func<bool> getStartupEnabled,
            Func<bool, bool> setStartupEnabled,
            Func<bool> getContextMenuEnabled,
            Action<bool> setContextMenuEnabled,
            Action onConfigSaved,
            Action onShowDock)
            : this(showOrbTab, appTitle, getStartupEnabled, setStartupEnabled, getContextMenuEnabled, setContextMenuEnabled, onConfigSaved, onShowDock, null, null)
        {
        }

        public ControlCenterWindow(
            bool showOrbTab,
            string appTitle,
            Func<bool> getStartupEnabled,
            Func<bool, bool> setStartupEnabled,
            Func<bool> getContextMenuEnabled,
            Action<bool> setContextMenuEnabled,
            Action onConfigSaved,
            Action onShowDock,
            Func<bool> getDockEnabled,
            Action<bool> setDockEnabled)
        {
            _showOrbTab = showOrbTab;
            _appTitle = string.IsNullOrWhiteSpace(appTitle) ? "Dockly" : appTitle;
            _getStartupEnabled = getStartupEnabled;
            _setStartupEnabled = setStartupEnabled;
            _getContextMenuEnabled = getContextMenuEnabled;
            _setContextMenuEnabled = setContextMenuEnabled;
            _onConfigSaved = onConfigSaved;
            _onShowDock = onShowDock;
            _getDockEnabled = getDockEnabled;
            _setDockEnabled = setDockEnabled;

            Title = _appTitle + " - Control Center";
            Width = 860;
            Height = 600;
            MinWidth = 760;
            MinHeight = 520;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BrushOf(ColBaseBg);
            FontFamily = UiFont;

            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(5),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(14)
            });

            SourceInitialized += delegate
            {
                try
                {
                    IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    int pref = 2; // DWMWCP_ROUND
                    DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
                }
                catch { }
            };

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    if (!string.IsNullOrEmpty(_editingCategoryId))
                    {
                        CancelCategoryEdit();
                        e.Handled = true;
                        return;
                    }
                    if (!(Keyboard.FocusedElement is TextBox))
                    {
                        Close();
                    }
                }
            };

            Activated += delegate
            {
                SyncFooterCheckboxes();
            };

            BuildLayout();
            BuildDarkScrollBarStyle();
            RefreshFromDisk();
            SyncFooterCheckboxes();
            SelectTab(false);
        }

        public void RefreshFromDisk()
        {
            if (_isModalOpen)
            {
                _pendingRefresh = true;
                return;
            }
            _pendingRefresh = false;

            _config = ConfigStore.LoadOrCreate();
            if (_config == null) _config = new DockConfig();
            if (_config.Categories == null) _config.Categories = new List<DockCategory>();

            if (!string.IsNullOrEmpty(_selectedCategoryId))
            {
                if (FindCategoryById(_selectedCategoryId) == null)
                {
                    _selectedCategoryId = null;
                }
            }
            if (string.IsNullOrEmpty(_selectedCategoryId) && _config.Categories.Count > 0)
            {
                _selectedCategoryId = _config.Categories[0].Id;
            }

            if (!string.IsNullOrEmpty(_editingCategoryId) && FindCategoryById(_editingCategoryId) == null)
            {
                CancelCategoryEdit();
            }

            UpdateThemeSwitcherVisuals();
            SyncFooterCheckboxes();
            RebuildCategoriesList();
            RebuildRightColumn();
        }

        public void SelectTab(bool orbTab)
        {
            if (!_showOrbTab) orbTab = false;
            _isOrbTabSelected = orbTab;

            if (_dockContentHost != null)
            {
                _dockContentHost.Visibility = orbTab ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_orbContentHost != null)
            {
                _orbContentHost.Visibility = orbTab ? Visibility.Visible : Visibility.Collapsed;
            }

            UpdateTabVisuals(_dockTabText, _dockTabIndicator, !orbTab);
            if (_showOrbTab && _orbTabText != null && _orbTabIndicator != null)
            {
                UpdateTabVisuals(_orbTabText, _orbTabIndicator, orbTab);
            }
        }

        public void RenderPreviewToPng(string outPath, bool selectOrbTab)
        {
            if (string.IsNullOrWhiteSpace(outPath)) return;

            SelectTab(selectOrbTab);

            FrameworkElement root = _rootBorder != null ? (FrameworkElement)_rootBorder : (Content as FrameworkElement);
            if (root == null) return;

            double w = Width > 0 ? Width : 860;
            double h = Height > 0 ? Height : 600;

            try
            {
                RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            }
            catch
            {
                // Ignore if already initialized
            }

            root.Measure(new Size(w, h));
            root.Arrange(new Rect(0, 0, w, h));
            root.UpdateLayout();

            RenderTargetBitmap rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);

            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }
        }

        private void BuildLayout()
        {
            _rootBorder = new Border
            {
                Background = BrushOf(ColBaseBg),
                BorderBrush = BrushOf(ColBarBorder),
                BorderThickness = new Thickness(1)
            };

            Grid mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });

            Border topBar = BuildTopBar();
            Grid.SetRow(topBar, 0);
            mainGrid.Children.Add(topBar);

            Grid bodyHost = new Grid { Margin = new Thickness(0) };
            Grid.SetRow(bodyHost, 1);

            _dockContentHost = BuildDockTabContent();
            bodyHost.Children.Add(_dockContentHost);

            if (_showOrbTab)
            {
                _orbContentHost = BuildOrbTabContent();
                _orbContentHost.Visibility = Visibility.Collapsed;
                bodyHost.Children.Add(_orbContentHost);
            }

            mainGrid.Children.Add(bodyHost);

            Border footerBar = BuildFooterBar();
            Grid.SetRow(footerBar, 2);
            mainGrid.Children.Add(footerBar);

            _rootBorder.Child = mainGrid;
            Content = _rootBorder;
        }

        private Border BuildTopBar()
        {
            Border bar = new Border
            {
                Background = BrushOf(Color.FromRgb(0x0D, 0x0E, 0x13)),
                BorderBrush = BrushOf(Color.FromRgb(0x1D, 0x20, 0x2A)),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            bar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed && IsDragSurface(e.OriginalSource))
                {
                    try { DragMove(); } catch { }
                }
            };

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel brandPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 24, 0)
            };
            Border appBadge = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 0, 10, 0)
            };
            BitmapSource exeLogo = IconExtractor.GetIcon(System.Reflection.Assembly.GetExecutingAssembly().Location, null);
            if (exeLogo != null)
            {
                Image logoImg = new Image
                {
                    Source = exeLogo,
                    Width = 24,
                    Height = 24,
                    Stretch = Stretch.Uniform
                };
                RenderOptions.SetBitmapScalingMode(logoImg, BitmapScalingMode.HighQuality);
                appBadge.Child = logoImg;
            }
            else
            {
                appBadge.Child = new TextBlock
                {
                    Text = "\uE8A9",
                    FontFamily = IconFont,
                    FontSize = 14,
                    Foreground = BrushOf(Color.FromRgb(0x8A, 0xB4, 0xF8)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            brandPanel.Children.Add(appBadge);
            brandPanel.Children.Add(new TextBlock
            {
                Text = _appTitle,
                Foreground = BrushOf(ColTextPrimary),
                FontFamily = UiFont,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(brandPanel, 0);
            grid.Children.Add(brandPanel);

            StackPanel tabsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            _dockTabBtn = CreateUnderlineTab("Dock", out _dockTabText, out _dockTabIndicator);
            _dockTabBtn.Click += delegate { SelectTab(false); };
            tabsPanel.Children.Add(_dockTabBtn);

            if (_showOrbTab)
            {
                _orbTabBtn = CreateUnderlineTab("Water Orb", out _orbTabText, out _orbTabIndicator);
                _orbTabBtn.Margin = new Thickness(6, 0, 0, 0);
                _orbTabBtn.Click += delegate { SelectTab(true); };
                tabsPanel.Children.Add(_orbTabBtn);
            }

            Grid.SetColumn(tabsPanel, 1);
            grid.Children.Add(tabsPanel);

            StackPanel winControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            Border themePill = new Border
            {
                Background = BrushOf(Color.FromRgb(0x14, 0x17, 0x20)),
                BorderBrush = BrushOf(Color.FromRgb(0x25, 0x2B, 0x3A)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel themeStack = new StackPanel { Orientation = Orientation.Horizontal };
            string[][] themeDefs = new string[][]
            {
                new string[] { "liquid-glass", "Glass" },
                new string[] { "ice-frost", "Frost" },
                new string[] { "stone-roots", "Stone" },
                new string[] { "raw-crystal", "Crystal" },
                new string[] { "astrolabe", "Brass" }
            };
            _themeButtons.Clear();
            foreach (string[] td in themeDefs)
            {
                string id = td[0];
                Button tb = CreateThemePillButton(td[1]);
                tb.Click += delegate { SetDockTheme(id); };
                _themeButtons[id] = tb;
                themeStack.Children.Add(tb);
            }
            themePill.Child = themeStack;
            winControls.Children.Add(themePill);
            UpdateThemeSwitcherVisuals();

            Button minBtn = CreateChromeButton("\uE921", "Minimize", false);
            minBtn.Click += delegate { WindowState = WindowState.Minimized; };
            Button closeBtn = CreateChromeButton("\uE8BB", "Close", true);
            closeBtn.Click += delegate { Close(); };
            winControls.Children.Add(minBtn);
            winControls.Children.Add(closeBtn);

            Grid.SetColumn(winControls, 2);
            grid.Children.Add(winControls);

            bar.Child = grid;
            return bar;
        }

        private bool IsDragSurface(object source)
        {
            DependencyObject current = source as DependencyObject;
            while (current != null)
            {
                if (current is ButtonBase) return false;
                current = VisualTreeHelper.GetParent(current);
            }
            return true;
        }

        private Button CreateUnderlineTab(string title, out TextBlock textBlock, out Border indicator)
        {
            Grid inner = new Grid { Height = 47 };
            textBlock = new TextBlock
            {
                Text = title,
                FontFamily = UiFont,
                FontSize = 13,
                Foreground = BrushOf(ColTextMuted),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 0)
            };
            indicator = new Border
            {
                Height = 2,
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(1)
            };
            inner.Children.Add(textBlock);
            inner.Children.Add(indicator);

            Button btn = new Button
            {
                Content = inner,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                Focusable = false
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "TabBg";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, BrushOf(Color.FromArgb(40, 255, 255, 255)), "TabBg"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private void UpdateTabVisuals(TextBlock textBlock, Border indicator, bool active)
        {
            if (textBlock != null)
            {
                textBlock.Foreground = BrushOf(active ? ColTextPrimary : ColTextMuted);
                textBlock.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
            if (indicator != null)
            {
                indicator.Background = active ? BrushOf(ColAccent) : Brushes.Transparent;
            }
        }

        private Button CreateChromeButton(string glyph, string tooltip, bool isClose)
        {
            Button btn = new Button
            {
                Width = 44,
                Height = 47,
                ToolTip = tooltip,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Focusable = false,
                Content = new TextBlock
                {
                    Text = glyph,
                    FontFamily = IconFont,
                    FontSize = 11,
                    Foreground = BrushOf(ColTextMuted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "ChromeBg";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(
                Border.BackgroundProperty,
                BrushOf(isClose ? ColDangerHover : Color.FromRgb(0x23, 0x28, 0x34)),
                "ChromeBg"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private Grid BuildDockTabContent()
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border leftCard = BuildLeftCategoriesCard();
            Grid.SetColumn(leftCard, 0);
            grid.Children.Add(leftCard);

            _rightCard = BuildRightSubItemsCard();
            Grid.SetColumn(_rightCard, 1);
            grid.Children.Add(_rightCard);

            return grid;
        }

        private Border BuildLeftCategoriesCard()
        {
            Border card = new Border
            {
                Background = BrushOf(Color.FromRgb(0x0D, 0x0E, 0x13)),
                BorderBrush = BrushOf(Color.FromRgb(0x1D, 0x20, 0x2A)),
                BorderThickness = new Thickness(0, 0, 1, 0),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(12, 14, 12, 12)
            };

            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid header = new Grid { Margin = new Thickness(6, 2, 6, 10) };
            header.Children.Add(new TextBlock
            {
                Text = "Categories",
                Foreground = BrushOf(ColTextMuted),
                FontFamily = UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            _catCountLabel = new TextBlock
            {
                Text = "0",
                Foreground = BrushOf(ColTextMuted),
                FontFamily = UiFont,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(_catCountLabel);
            Grid.SetRow(header, 0);
            layout.Children.Add(header);

            ScrollViewer sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 0, 0, 10)
            };
            _categoriesListPanel = new StackPanel();
            sv.Content = _categoriesListPanel;
            Grid.SetRow(sv, 1);
            layout.Children.Add(sv);

            Button newCatBtn = CreateButton("+  New Category", false, 36, new Thickness(12, 0, 12, 0));
            newCatBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            newCatBtn.Click += delegate { OpenCategoryModal(null); };
            Grid.SetRow(newCatBtn, 2);
            layout.Children.Add(newCatBtn);

            card.Child = layout;
            return card;
        }

        private Border BuildRightSubItemsCard()
        {
            Border card = new Border
            {
                Background = BrushOf(Color.FromRgb(0x11, 0x13, 0x19)),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(26, 20, 26, 14),
                AllowDrop = true
            };

            card.DragEnter += OnRightCardDragOver;
            card.DragOver += OnRightCardDragOver;
            card.DragLeave += delegate
            {
                card.BorderBrush = BrushOf(ColCardBorder);
            };
            card.Drop += OnRightCardDrop;

            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Clean Header: Icon + Title + Folder/Add actions
            Grid header = new Grid { Margin = new Thickness(2, 0, 2, 16) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _selectedCatIconHost = new Border
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_selectedCatIconHost, 0);
            header.Children.Add(_selectedCatIconHost);

            StackPanel titleGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _selectedCatHeaderText = new TextBlock
            {
                Text = "Items",
                Foreground = BrushOf(ColTextPrimary),
                FontFamily = UiFont,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleGroup.Children.Add(_selectedCatHeaderText);

            _linkedFolderBadge = new Border
            {
                Background = BrushOf(ColInputBg),
                BorderBrush = BrushOf(ColInputBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = new TextBlock
                {
                    Text = "Synced Folder",
                    Foreground = BrushOf(ColTextMuted),
                    FontFamily = UiFont,
                    FontSize = 10.5
                }
            };
            titleGroup.Children.Add(_linkedFolderBadge);
            Grid.SetColumn(titleGroup, 1);
            header.Children.Add(titleGroup);

            StackPanel headerActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _openFolderHeaderBtn = CreateSmallIconButton("\uE838", "Open Category Folder");
            _openFolderHeaderBtn.Width = 34;
            _openFolderHeaderBtn.Height = 34;
            _openFolderHeaderBtn.Margin = new Thickness(0, 0, 8, 0);
            _openFolderHeaderBtn.Click += delegate
            {
                DockCategory sel = FindCategoryById(_selectedCategoryId);
                if (sel != null)
                {
                    string dir = ConfigStore.GetCategoryFolder(sel);
                    try { System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\""); } catch { }
                }
            };
            headerActions.Children.Add(_openFolderHeaderBtn);

            _addItemHeaderBtn = CreateButton("+  Add Item", true, 34, new Thickness(14, 0, 14, 0));
            _addItemHeaderBtn.Click += delegate
            {
                DockCategory sel = FindCategoryById(_selectedCategoryId);
                if (sel != null) OpenAddItemModal(sel);
            };
            headerActions.Children.Add(_addItemHeaderBtn);

            Grid.SetColumn(headerActions, 2);
            header.Children.Add(headerActions);

            Grid.SetRow(header, 0);
            layout.Children.Add(header);

            // Clean 4-column Tile Grid
            ScrollViewer sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            StackPanel contentHost = new StackPanel();
            _directActionNotice = new Border
            {
                Background = BrushOf(ColSubCardBg),
                BorderBrush = BrushOf(ColCardBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 12, 14, 12),
                Visibility = Visibility.Collapsed,
                Child = new TextBlock
                {
                    Text = "This is a direct-action tile (like Recycle Bin).",
                    Foreground = BrushOf(ColTextMuted),
                    FontFamily = UiFont,
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            contentHost.Children.Add(_directActionNotice);

            _subItemsGridPanel = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            contentHost.Children.Add(_subItemsGridPanel);

            _subItemsListPanel = new StackPanel { Visibility = Visibility.Collapsed };
            _subItemFormCard = new Border { Visibility = Visibility.Collapsed };
            _subItemFormHeader = new TextBlock();
            _catNameBox = new TextBox();
            _catFolderBox = new TextBox();
            _itemNameBox = new TextBox();
            _itemPathBox = new TextBox();

            sv.Content = contentHost;
            Grid.SetRow(sv, 1);
            layout.Children.Add(sv);

            card.Child = layout;
            return card;
        }

        private Grid BuildOrbTabContent()
        {
            Grid host = new Grid();
            Border card = new Border
            {
                Background = BrushOf(ColCardBg),
                BorderBrush = BrushOf(ColCardBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(32, 28, 32, 28),
                MaxWidth = 440,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            StackPanel stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Border iconBadge = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(10),
                Background = BrushOf(Color.FromArgb(30, 0x3B, 0x82, 0xF6)),
                BorderBrush = BrushOf(Color.FromArgb(80, 0x3B, 0x82, 0xF6)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 14),
                Child = new TextBlock
                {
                    Text = "\uE774",
                    FontFamily = IconFont,
                    FontSize = 20,
                    Foreground = BrushOf(ColAccent),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            stack.Children.Add(iconBadge);

            stack.Children.Add(new TextBlock
            {
                Text = "Water Orb",
                Foreground = BrushOf(ColTextPrimary),
                FontFamily = UiFont,
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            });

            stack.Children.Add(new TextBlock
            {
                Text = "Wallpaper controls and customization will appear here in a future update.",
                Foreground = BrushOf(ColTextMuted),
                FontFamily = UiFont,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            card.Child = stack;
            host.Children.Add(card);
            return host;
        }

        private Button CreateThemePillButton(string text)
        {
            Button btn = new Button
            {
                Content = text,
                Height = 22,
                Padding = new Thickness(9, 0, 9, 0),
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = BrushOf(ColTextMuted),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            btn.Template = tpl;
            return btn;
        }

        private void UpdateThemeSwitcherVisuals()
        {
            string active = (_config != null && !string.IsNullOrWhiteSpace(_config.DockTheme))
                ? _config.DockTheme
                : "liquid-glass";
            foreach (KeyValuePair<string, Button> kv in _themeButtons)
            {
                bool isSel = string.Equals(kv.Key, active, StringComparison.OrdinalIgnoreCase);
                kv.Value.Background = isSel ? BrushOf(Color.FromRgb(0x23, 0x2E, 0x42)) : Brushes.Transparent;
                kv.Value.Foreground = isSel ? BrushOf(Color.FromRgb(0x56, 0xD2, 0xFF)) : BrushOf(ColTextMuted);
            }
        }

        private void SetDockTheme(string themeId)
        {
            if (_config == null) return;
            _config.DockTheme = string.IsNullOrWhiteSpace(themeId) ? "liquid-glass" : themeId.Trim().ToLowerInvariant();
            UpdateThemeSwitcherVisuals();
            try
            {
                ConfigStore.Save(_config);
                if (_onConfigSaved != null) _onConfigSaved();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save theme:\n" + ex.Message, _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SyncFooterCheckboxes();
            }
        }

        private Border BuildFooterBar()
        {
            Border bar = new Border
            {
                Background = BrushOf(Color.FromRgb(0x0D, 0x0E, 0x13)),
                BorderBrush = BrushOf(Color.FromRgb(0x1D, 0x20, 0x2A)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(20, 0, 20, 0)
            };

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid leftPanel = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            leftPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            leftPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            leftPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _startupCheckBox = CreateCheckBox("Fast Startup (Windows Logon)");
            _startupCheckBox.Margin = new Thickness(0, 0, 14, 0);
            _startupCheckBox.Checked += delegate { OnStartupToggled(true); };
            _startupCheckBox.Unchecked += delegate { OnStartupToggled(false); };
            Grid.SetColumn(_startupCheckBox, 0);
            leftPanel.Children.Add(_startupCheckBox);

            _contextMenuCheckBox = CreateCheckBox("Right-click 'Send to Dockly' & 'Make a shortcut'");
            _contextMenuCheckBox.Margin = new Thickness(0, 0, 10, 0);
            _contextMenuCheckBox.Checked += delegate { OnContextMenuToggled(true); };
            _contextMenuCheckBox.Unchecked += delegate { OnContextMenuToggled(false); };
            Grid.SetColumn(_contextMenuCheckBox, 1);
            leftPanel.Children.Add(_contextMenuCheckBox);

            TextBlock win11Hint = new TextBlock
            {
                Text = "Win 11: Show more options / Shift+Right-click",
                Foreground = BrushOf(ColTextMuted),
                FontFamily = UiFont,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(win11Hint, 2);
            leftPanel.Children.Add(win11Hint);

            Grid.SetColumn(leftPanel, 0);
            grid.Children.Add(leftPanel);

            StackPanel rightFooter = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (_getDockEnabled != null && _setDockEnabled != null)
            {
                _dockActiveCheckBox = CreateCheckBox("Dock Active");
                _dockActiveCheckBox.Margin = new Thickness(0, 0, 12, 0);
                _dockActiveCheckBox.Checked += delegate { OnDockActiveToggled(true); };
                _dockActiveCheckBox.Unchecked += delegate { OnDockActiveToggled(false); };
                rightFooter.Children.Add(_dockActiveCheckBox);
            }

            Button showDockBtn = CreateButton("Show Dock", false, 28, new Thickness(12, 0, 12, 0));
            showDockBtn.VerticalAlignment = VerticalAlignment.Center;
            showDockBtn.Click += delegate
            {
                if (_onShowDock != null) _onShowDock();
                SyncFooterCheckboxes();
            };
            rightFooter.Children.Add(showDockBtn);

            Grid.SetColumn(rightFooter, 1);
            grid.Children.Add(rightFooter);

            bar.Child = grid;
            return bar;
        }

        private void SyncFooterCheckboxes()
        {
            _suppressToggleEvents = true;
            try
            {
                if (_dockActiveCheckBox != null)
                {
                    _dockActiveCheckBox.IsChecked = _getDockEnabled != null && _getDockEnabled();
                }
                if (_startupCheckBox != null)
                {
                    _startupCheckBox.IsChecked = _getStartupEnabled != null && _getStartupEnabled();
                }
                if (_contextMenuCheckBox != null)
                {
                    _contextMenuCheckBox.IsChecked = _getContextMenuEnabled != null && _getContextMenuEnabled();
                }
            }
            finally
            {
                _suppressToggleEvents = false;
            }
        }

        private void OnDockActiveToggled(bool enabled)
        {
            if (_suppressToggleEvents || _setDockEnabled == null) return;
            _setDockEnabled(enabled);
        }

        private void OnStartupToggled(bool enabled)
        {
            if (_suppressToggleEvents || _setStartupEnabled == null) return;
            try
            {
                bool ok = _setStartupEnabled(enabled);
                if (!ok)
                {
                    MessageBox.Show(this, "Could not update Windows startup setting.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update Windows startup setting:\n" + ex.Message, _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SyncFooterCheckboxes();
            }
        }

        private void OnContextMenuToggled(bool enabled)
        {
            if (_suppressToggleEvents || _setContextMenuEnabled == null) return;
            try
            {
                _setContextMenuEnabled(enabled);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update Explorer context menu:\n" + ex.Message, _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SyncFooterCheckboxes();
            }
        }

        private void RebuildCategoriesList()
        {
            if (_categoriesListPanel == null) return;
            _categoriesListPanel.Children.Clear();

            List<DockCategory> cats = _config != null && _config.Categories != null
                ? _config.Categories
                : new List<DockCategory>();

            if (_catCountLabel != null)
            {
                _catCountLabel.Text = cats.Count + (cats.Count == 1 ? " category" : " categories");
            }

            foreach (DockCategory category in cats)
            {
                DockCategory cat = category;
                bool isSelected = string.Equals(cat.Id, _selectedCategoryId, StringComparison.OrdinalIgnoreCase);

                Border row = new Border
                {
                    Background = isSelected ? BrushOf(ColRowSelectedBg) : Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 8, 8, 8),
                    Margin = new Thickness(0, 0, 0, 4),
                    Cursor = Cursors.Hand
                };

                Grid rowGrid = new Grid();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border iconHost = new Border
                {
                    Width = 24,
                    Height = 24,
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                iconHost.Child = BuildCategoryIconVisual(cat, 22);
                Grid.SetColumn(iconHost, 0);
                rowGrid.Children.Add(iconHost);

                TextBlock nameLbl = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(cat.Name) ? "Untitled" : cat.Name,
                    Foreground = BrushOf(isSelected ? ColTextPrimary : ColTextMuted),
                    FontFamily = UiFont,
                    FontSize = 13,
                    FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(nameLbl, 1);
                rowGrid.Children.Add(nameLbl);

                StackPanel rowActions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.0
                };

                Button editBtn = CreateSmallIconButton("\uE70F", "Edit category");
                editBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    OpenCategoryModal(cat);
                };
                rowActions.Children.Add(editBtn);

                Button delBtn = CreateSmallIconButton("\uE74D", "Delete category");
                delBtn.Margin = new Thickness(2, 0, 0, 0);
                delBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    DeleteCategory(cat);
                };
                rowActions.Children.Add(delBtn);

                Grid.SetColumn(rowActions, 2);
                rowGrid.Children.Add(rowActions);

                row.Child = rowGrid;

                row.MouseEnter += delegate
                {
                    rowActions.Opacity = 1.0;
                    if (!string.Equals(cat.Id, _selectedCategoryId, StringComparison.OrdinalIgnoreCase))
                    {
                        row.Background = BrushOf(ColRowHoverBg);
                        nameLbl.Foreground = BrushOf(ColTextPrimary);
                    }
                };
                row.MouseLeave += delegate
                {
                    rowActions.Opacity = 0.0;
                    bool sel = string.Equals(cat.Id, _selectedCategoryId, StringComparison.OrdinalIgnoreCase);
                    row.Background = sel ? BrushOf(ColRowSelectedBg) : Brushes.Transparent;
                    nameLbl.Foreground = BrushOf(sel ? ColTextPrimary : ColTextMuted);
                };
                row.MouseLeftButtonUp += delegate
                {
                    _selectedCategoryId = cat.Id;
                    RebuildCategoriesList();
                    RebuildRightColumn();
                };

                _categoriesListPanel.Children.Add(row);
            }
        }

        private string GetCategorySubtitle(DockCategory cat)
        {
            if (cat == null) return "";
            if (!string.IsNullOrWhiteSpace(cat.DirectActionPath)) return "Direct action";
            if (!string.IsNullOrWhiteSpace(cat.FolderPath)) return "Linked folder";
            int count = cat.Items != null ? cat.Items.Count : 0;
            return count + (count == 1 ? " item" : " items");
        }

        private void RebuildRightColumn()
        {
            if (_subItemsGridPanel == null) return;
            _subItemsGridPanel.Children.Clear();
            _selectedCatIconHost.Child = null;

            DockCategory selectedCat = FindCategoryById(_selectedCategoryId);
            if (selectedCat == null)
            {
                _selectedCatHeaderText.Text = "Select a Category";
                _linkedFolderBadge.Visibility = Visibility.Collapsed;
                _directActionNotice.Visibility = Visibility.Collapsed;
                if (_addItemHeaderBtn != null) _addItemHeaderBtn.Visibility = Visibility.Collapsed;
                if (_openFolderHeaderBtn != null) _openFolderHeaderBtn.Visibility = Visibility.Collapsed;
                return;
            }

            _selectedCatIconHost.Child = BuildCategoryIconVisual(selectedCat, 26);
            _selectedCatHeaderText.Text = selectedCat.Name ?? "";

            bool hasLinkedFolder = !string.IsNullOrWhiteSpace(selectedCat.FolderPath);
            _linkedFolderBadge.Visibility = hasLinkedFolder ? Visibility.Visible : Visibility.Collapsed;

            bool isDirectAction = !string.IsNullOrWhiteSpace(selectedCat.DirectActionPath);
            if (_addItemHeaderBtn != null)
            {
                _addItemHeaderBtn.Visibility = isDirectAction ? Visibility.Collapsed : Visibility.Visible;
            }
            if (_openFolderHeaderBtn != null)
            {
                _openFolderHeaderBtn.Visibility = isDirectAction ? Visibility.Collapsed : Visibility.Visible;
            }

            if (isDirectAction)
            {
                _directActionNotice.Visibility = Visibility.Visible;
                return;
            }
            _directActionNotice.Visibility = Visibility.Collapsed;

            List<DockItem> items = ConfigStore.ResolveCategoryItems(selectedCat);
            if (items.Count == 0)
            {
                _subItemsGridPanel.Children.Add(new TextBlock
                {
                    Text = "Empty category. Click '+ Add Item' or drag files here.",
                    Foreground = BrushOf(ColTextMuted),
                    FontFamily = UiFont,
                    FontSize = 13,
                    Margin = new Thickness(4, 16, 4, 0)
                });
                return;
            }

            foreach (DockItem dockItem in items)
            {
                DockItem item = dockItem;
                Border tile = new Border
                {
                    Width = 122,
                    Height = 108,
                    Background = BrushOf(Color.FromRgb(0x1B, 0x1E, 0x27)),
                    BorderBrush = BrushOf(Color.FromRgb(0x26, 0x2A, 0x36)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 0, 12, 12),
                    Cursor = Cursors.Hand,
                    ToolTip = item.Path
                };

                Grid tileGrid = new Grid();

                Button removeBtn = CreateSmallIconButton("\uE711", "Remove");
                removeBtn.Width = 22;
                removeBtn.Height = 22;
                removeBtn.HorizontalAlignment = HorizontalAlignment.Right;
                removeBtn.VerticalAlignment = VerticalAlignment.Top;
                removeBtn.Margin = new Thickness(0, -4, -4, 0);
                removeBtn.Opacity = 0.0;
                removeBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    RemoveItemFromCategory(selectedCat, item);
                };
                Panel.SetZIndex(removeBtn, 10);
                tileGrid.Children.Add(removeBtn);

                StackPanel stack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Border iconHost = new Border
                {
                    Width = 42,
                    Height = 42,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 8)
                };
                iconHost.Child = BuildSubItemIconVisual(item, 38);
                stack.Children.Add(iconHost);

                string dispName = string.IsNullOrWhiteSpace(item.Name)
                    ? ConfigStore.CleanDisplayName(item.Path)
                    : item.Name;
                stack.Children.Add(new TextBlock
                {
                    Text = dispName,
                    Foreground = BrushOf(ColTextPrimary),
                    FontFamily = UiFont,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 100
                });

                tileGrid.Children.Add(stack);
                tile.Child = tileGrid;

                tile.MouseEnter += delegate
                {
                    tile.Background = BrushOf(ColRowHoverBg);
                    tile.BorderBrush = BrushOf(Color.FromRgb(0x38, 0x42, 0x58));
                    removeBtn.Opacity = 0.85;
                };
                tile.MouseLeave += delegate
                {
                    tile.Background = BrushOf(Color.FromRgb(0x1B, 0x1E, 0x27));
                    tile.BorderBrush = BrushOf(Color.FromRgb(0x26, 0x2A, 0x36));
                    removeBtn.Opacity = 0.0;
                };
                tile.MouseLeftButtonUp += delegate
                {
                    string err;
                    if (!LaunchGuard.TryLaunch(item.Path, out err) && !string.IsNullOrEmpty(err))
                    {
                        MessageBox.Show(this, "Could not open:\n" + item.Path + "\n\n" + err, _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                };

                _subItemsGridPanel.Children.Add(tile);
            }
        }

        private void RemoveItemFromCategory(DockCategory cat, DockItem item)
        {
            if (cat == null || item == null) return;
            bool removedFromList = false;
            if (cat.Items != null)
            {
                for (int i = cat.Items.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(cat.Items[i].Path, item.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        cat.Items.RemoveAt(i);
                        removedFromList = true;
                    }
                }
            }

            if (!removedFromList && !string.IsNullOrWhiteSpace(item.Path) &&
                !string.IsNullOrWhiteSpace(cat.FolderPath))
            {
                string fullItem;
                string fullFolder;
                try
                {
                    fullItem = Path.GetFullPath(item.Path);
                    fullFolder = Path.GetFullPath(cat.FolderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                }
                catch
                {
                    fullItem = string.Empty;
                    fullFolder = string.Empty;
                }

                if (!string.IsNullOrEmpty(fullItem) &&
                    !string.IsNullOrEmpty(fullFolder) &&
                    fullItem.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase))
                {
                    _isModalOpen = true;
                    MessageBoxResult res;
                    try
                    {
                        res = MessageBox.Show(
                            this,
                            "Move '" + item.Name + "' from " + cat.Name + " folder to the Recycle Bin?",
                            _appTitle,
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);
                    }
                    finally
                    {
                        _isModalOpen = false;
                    }
                    if (res != MessageBoxResult.Yes) return;

                    try
                    {
                        if (File.Exists(fullItem) || Directory.Exists(fullItem))
                        {
                            MoveToRecycleBin(fullItem);
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Could not remove:\n" + ex.Message, _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
            }

            SaveConfig();
            if (_pendingRefresh) RefreshFromDisk();
            else
            {
                RebuildCategoriesList();
                RebuildRightColumn();
            }
        }

        private void OpenCategoryModal(DockCategory existing)
        {
            string existingId = existing != null ? existing.Id : null;
            _isModalOpen = true;
            try
            {
                Window modal = new Window
                {
                    Title = existing == null ? "New Category" : "Edit Category",
                    Width = 400,
                    Height = 275,
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = this,
                    Background = BrushOf(ColBaseBg),
                    FontFamily = UiFont
                };
                modal.SourceInitialized += delegate
                {
                    try
                    {
                        IntPtr h = new System.Windows.Interop.WindowInteropHelper(modal).Handle;
                        int p = 2;
                        DwmSetWindowAttribute(h, 33, ref p, sizeof(int));
                    }
                    catch { }
                };

                string customIcon = existing != null ? existing.CustomIconPath : null;
                Border root = new Border
                {
                    BorderBrush = BrushOf(ColCardBorder),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(20)
                };
                StackPanel sp = new StackPanel();
                sp.Children.Add(new TextBlock
                {
                    Text = existing == null ? "New Category" : "Edit Category",
                    Foreground = BrushOf(ColTextPrimary),
                    FontSize = 16,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 14)
                });

                StackPanel iconRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                Border preview = new Border
                {
                    Width = 44,
                    Height = 44,
                    CornerRadius = new CornerRadius(10),
                    Background = BrushOf(ColInputBg),
                    BorderBrush = BrushOf(ColInputBorder),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 10, 0)
                };
                Action refreshPreview = delegate
                {
                    DockCategory temp = new DockCategory
                    {
                        Id = existing != null ? existing.Id : "",
                        Name = existing != null ? existing.Name : "",
                        CustomIconPath = customIcon,
                        FolderPath = existing != null ? existing.FolderPath : null
                    };
                    preview.Child = BuildCategoryIconVisual(temp, 28);
                };
                refreshPreview();
                iconRow.Children.Add(preview);

                Button chooseIcon = CreateButton("Choose Icon...", false, 30, new Thickness(12, 0, 12, 0));
                chooseIcon.Margin = new Thickness(0, 0, 6, 0);
                TextBox nameBox = CreateTextBox(existing != null ? existing.Name : "");
                nameBox.MaxLength = 120;
                chooseIcon.Click += delegate
                {
                    Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = "Choose Category Icon",
                        Filter = "Images & Icons (*.png;*.jpg;*.jpeg;*.bmp;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.ico"
                    };
                    if (dlg.ShowDialog(modal) == true)
                    {
                        string rel = CopyIconToIconsFolder(dlg.FileName, !string.IsNullOrWhiteSpace(nameBox.Text) ? nameBox.Text : "cat");
                        if (!string.IsNullOrEmpty(rel))
                        {
                            customIcon = rel;
                            refreshPreview();
                        }
                    }
                };
                iconRow.Children.Add(chooseIcon);

                Button clearIcon = CreateButton("Clear", false, 30, new Thickness(10, 0, 10, 0));
                clearIcon.Click += delegate { customIcon = null; refreshPreview(); };
                iconRow.Children.Add(clearIcon);
                sp.Children.Add(iconRow);

                sp.Children.Add(new TextBlock
                {
                    Text = "Add an image (.png, .jpg, .jpeg, .bmp) or .ico icon file.",
                    Foreground = BrushOf(ColTextMuted),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 0, 12)
                });

                sp.Children.Add(CreateFieldLabel("Category Name"));
                nameBox.Margin = new Thickness(0, 0, 0, 18);
                sp.Children.Add(nameBox);

                StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                Button cancelBtn = CreateButton("Cancel", false, 32, new Thickness(14, 0, 14, 0));
                cancelBtn.Margin = new Thickness(0, 0, 8, 0);
                cancelBtn.Click += delegate { modal.Close(); };
                Button saveBtn = CreateButton("Save", true, 32, new Thickness(18, 0, 18, 0));
                saveBtn.Click += delegate
                {
                    string nm = (nameBox.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(nm))
                    {
                        MessageBox.Show(modal, "Please enter a category name.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }

                    DockCategory current = string.IsNullOrEmpty(existingId) ? null : FindCategoryById(existingId);
                    if (!string.IsNullOrEmpty(existingId) && current == null)
                    {
                        MessageBox.Show(modal, "This category no longer exists.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                        modal.Close();
                        return;
                    }

                    if (_config != null && _config.Categories != null)
                    {
                        foreach (DockCategory other in _config.Categories)
                        {
                            if (other == null || other == current) continue;
                            if (string.Equals(other.Name, nm, StringComparison.OrdinalIgnoreCase))
                            {
                                MessageBox.Show(modal, "A category named '" + nm + "' already exists.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                                return;
                            }
                        }
                    }

                    if (current != null && !string.IsNullOrWhiteSpace(current.DirectActionPath))
                    {
                        current.Name = nm;
                        current.CustomIconPath = customIcon;
                        SaveConfig();
                        RebuildCategoriesList();
                        RebuildRightColumn();
                        modal.Close();
                        return;
                    }

                    string fld = Path.Combine(ConfigStore.GetDockRootFolder(), ConfigStore.SanitizeFolderName(nm));
                    if (current != null)
                    {
                        if (!string.IsNullOrWhiteSpace(current.FolderPath) &&
                            Directory.Exists(current.FolderPath) &&
                            !string.Equals(current.FolderPath, fld, StringComparison.OrdinalIgnoreCase))
                        {
                            if (Directory.Exists(fld))
                            {
                                MessageBox.Show(modal, "A folder for '" + nm + "' already exists in Dockly_Desktop.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                                return;
                            }
                            try { Directory.Move(current.FolderPath, fld); }
                            catch { fld = current.FolderPath; }
                        }
                        if (!Directory.Exists(fld))
                        {
                            try { Directory.CreateDirectory(fld); } catch { }
                        }
                        current.Name = nm;
                        current.CustomIconPath = customIcon;
                        current.FolderPath = fld;
                    }
                    else
                    {
                        if (Directory.Exists(fld))
                        {
                            MessageBox.Show(modal, "A folder for '" + nm + "' already exists in Dockly_Desktop.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                            return;
                        }
                        try { Directory.CreateDirectory(fld); } catch { }
                        DockCategory created = new DockCategory
                        {
                            Id = GenerateUniqueCategoryId(nm),
                            Name = nm,
                            Glyph = "\uE8B7",
                            AccentHex = "#4E8DF5",
                            CustomIconPath = customIcon,
                            FolderPath = fld
                        };
                        if (_config.Categories == null) _config.Categories = new List<DockCategory>();
                        _config.Categories.Add(created);
                        _selectedCategoryId = created.Id;
                    }

                    string resolvedIcon = ResolvePath(customIcon);
                    if (!string.IsNullOrWhiteSpace(resolvedIcon) && File.Exists(resolvedIcon))
                    {
                        IconExtractor.ApplyFolderCustomIcon(fld, resolvedIcon);
                    }

                    SaveConfig();
                    RebuildCategoriesList();
                    RebuildRightColumn();
                    modal.Close();
                };
                btns.Children.Add(cancelBtn);
                btns.Children.Add(saveBtn);
                sp.Children.Add(btns);

                root.Child = sp;
                modal.Content = root;
                modal.ShowDialog();
            }
            finally
            {
                _isModalOpen = false;
                if (_pendingRefresh) RefreshFromDisk();
            }
        }

        private void OpenAddItemModal(DockCategory targetCat)
        {
            if (targetCat == null) return;
            string targetId = targetCat.Id;
            _isModalOpen = true;
            try
            {
                AddItemDialog dlg = new AddItemDialog(targetCat.Name);
                dlg.Owner = this;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                if (dlg.ShowDialog() == true && dlg.ResultItem != null && !string.IsNullOrWhiteSpace(dlg.ResultItem.Path))
                {
                    DockCategory currentCat = FindCategoryById(targetId);
                    if (currentCat == null) return;

                    string path = dlg.ResultItem.Path.Trim();
                    string name = string.IsNullOrWhiteSpace(dlg.ResultItem.Name)
                        ? ConfigStore.CleanDisplayName(path)
                        : dlg.ResultItem.Name.Trim();

                    if (!IconExtractor.IsWebUrl(path) && (File.Exists(path) || Directory.Exists(path)))
                    {
                        string dummy1, dummy2;
                        bool ok = ContextMenuRegistrar.HandleShortcutToCategoryCommand(currentCat.Id, path, "", out dummy1, out dummy2);
                        if (!ok)
                        {
                            MessageBox.Show(this, "Could not create shortcut in category folder.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        else if (_onConfigSaved != null)
                        {
                            _onConfigSaved();
                        }
                    }
                    else
                    {
                        if (currentCat.Items == null) currentCat.Items = new List<DockItem>();
                        currentCat.Items.Add(new DockItem
                        {
                            Name = name,
                            Path = path,
                            CustomIconPath = dlg.ResultItem.CustomIconPath
                        });
                        SaveConfig();
                    }

                    _selectedCategoryId = currentCat.Id;
                }
            }
            finally
            {
                _isModalOpen = false;
            }
            RefreshFromDisk();
        }

        private void PickCategoryIcon()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose Category Icon",
                Filter = "Icon & Image Files (*.png;*.jpg;*.jpeg;*.ico)|*.png;*.jpg;*.jpeg;*.ico|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                string slugSeed = !string.IsNullOrWhiteSpace(_catNameBox.Text)
                    ? _catNameBox.Text
                    : (!string.IsNullOrEmpty(_editingCategoryId) ? _editingCategoryId : "cat-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                string rel = CopyIconToIconsFolder(dlg.FileName, slugSeed);
                if (!string.IsNullOrWhiteSpace(rel))
                {
                    _catFormCustomIconPath = rel;
                    UpdateCategoryIconPreviewBox();
                }
            }
        }

        private void BrowseCategoryFolder()
        {
            using (System.Windows.Forms.FolderBrowserDialog fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.Description = "Select folder to link to this category";
                if (!string.IsNullOrWhiteSpace(_catFolderBox.Text) && Directory.Exists(_catFolderBox.Text))
                {
                    fbd.SelectedPath = _catFolderBox.Text;
                }
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                {
                    _catFolderBox.Text = fbd.SelectedPath;
                    if (string.IsNullOrWhiteSpace(_catNameBox.Text))
                    {
                        _catNameBox.Text = new DirectoryInfo(fbd.SelectedPath).Name;
                    }
                }
            }
        }

        private void BeginEditCategory(DockCategory cat)
        {
            if (cat == null) return;
            _editingCategoryId = cat.Id;
            _catFormHeader.Text = "Edit Category";
            _catSubmitBtn.Content = "Save Changes";
            _catCancelBtn.Visibility = Visibility.Visible;
            _catNameBox.Text = cat.Name ?? "";
            _catFolderBox.Text = cat.FolderPath ?? "";
            _catFormCustomIconPath = cat.CustomIconPath;
            UpdateCategoryIconPreviewBox();
            _catNameBox.Focus();
        }

        private void CancelCategoryEdit()
        {
            _editingCategoryId = null;
            if (_catFormHeader != null) _catFormHeader.Text = "Add Main Category";
            if (_catSubmitBtn != null) _catSubmitBtn.Content = "Add Category";
            if (_catCancelBtn != null) _catCancelBtn.Visibility = Visibility.Collapsed;
            if (_catNameBox != null) _catNameBox.Text = "";
            if (_catFolderBox != null) _catFolderBox.Text = "";
            _catFormCustomIconPath = null;
            UpdateCategoryIconPreviewBox();
        }

        private void SubmitCategoryForm()
        {
            string name = (_catNameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show("Please enter a category name.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                _catNameBox.Focus();
                return;
            }

            string folder = (_catFolderBox.Text ?? "").Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(folder)) folder = null;

            if (!string.IsNullOrEmpty(_editingCategoryId))
            {
                DockCategory existing = FindCategoryById(_editingCategoryId);
                if (existing != null)
                {
                    existing.Name = name;
                    existing.FolderPath = folder;
                    existing.CustomIconPath = _catFormCustomIconPath;
                    SaveConfig();
                    _selectedCategoryId = existing.Id;
                }
                CancelCategoryEdit();
            }
            else
            {
                string id = GenerateUniqueCategoryId(name);
                DockCategory cat = new DockCategory
                {
                    Id = id,
                    Name = name,
                    Glyph = "\uE8F1",
                    AccentHex = "#3B82F6",
                    CustomIconPath = _catFormCustomIconPath,
                    FolderPath = folder
                };
                _config.Categories.Add(cat);
                SaveConfig();
                _selectedCategoryId = cat.Id;

                _catNameBox.Text = "";
                _catFolderBox.Text = "";
                _catFormCustomIconPath = null;
                UpdateCategoryIconPreviewBox();
            }

            RebuildCategoriesList();
            RebuildRightColumn();
        }

        private void DeleteCategory(DockCategory cat)
        {
            if (cat == null) return;
            string catId = cat.Id;
            _isModalOpen = true;
            MessageBoxResult res;
            try
            {
                res = MessageBox.Show(
                    this,
                    "Delete category '" + cat.Name + "'?",
                    _appTitle,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
            }
            finally
            {
                _isModalOpen = false;
            }
            if (res != MessageBoxResult.Yes) return;

            DockCategory current = FindCategoryById(catId);
            if (current == null)
            {
                if (_pendingRefresh) RefreshFromDisk();
                return;
            }

            if (!string.IsNullOrWhiteSpace(current.FolderPath) && Directory.Exists(current.FolderPath))
            {
                try
                {
                    string dockRoot = Path.GetFullPath(ConfigStore.GetDockRootFolder()).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                    string fullCatFolder = Path.GetFullPath(current.FolderPath).TrimEnd('\\', '/');
                    if (fullCatFolder.StartsWith(dockRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        _isModalOpen = true;
                        MessageBoxResult delFolderRes;
                        try
                        {
                            delFolderRes = MessageBox.Show(
                                this,
                                "Also move the Dockly_Desktop folder '" + Path.GetFileName(fullCatFolder) + "' to the Recycle Bin?\n\n(If kept, Dockly will re-sync it on next refresh.)",
                                _appTitle,
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Question);
                        }
                        finally
                        {
                            _isModalOpen = false;
                        }
                        if (delFolderRes == MessageBoxResult.Yes)
                        {
                            MoveToRecycleBin(fullCatFolder);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not move category folder to Recycle Bin:\n" + ex.Message, _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            _config.Categories.Remove(current);
            if (string.Equals(_editingCategoryId, current.Id, StringComparison.OrdinalIgnoreCase))
            {
                CancelCategoryEdit();
            }
            if (string.Equals(_selectedCategoryId, current.Id, StringComparison.OrdinalIgnoreCase))
            {
                _selectedCategoryId = _config.Categories.Count > 0 ? _config.Categories[0].Id : null;
            }

            SaveConfig();
            RefreshFromDisk();
        }

        private void BrowseSubItemFile()
        {
            using (System.Windows.Forms.OpenFileDialog ofd = new System.Windows.Forms.OpenFileDialog())
            {
                ofd.Title = "Select Application, Shortcut, or File";
                ofd.DereferenceLinks = false;
                ofd.Filter = "All Files (*.*)|*.*|Shortcuts (*.lnk)|*.lnk|Programs (*.exe;*.bat)|*.exe;*.bat";
                if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(ofd.FileName))
                {
                    _itemPathBox.Text = ofd.FileName;
                    if (string.IsNullOrWhiteSpace(_itemNameBox.Text))
                    {
                        _itemNameBox.Text = ConfigStore.CleanDisplayName(ofd.FileName);
                    }
                }
            }
        }

        private void BrowseSubItemFolder()
        {
            using (System.Windows.Forms.FolderBrowserDialog fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.Description = "Select folder to add";
                if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                {
                    _itemPathBox.Text = fbd.SelectedPath;
                    if (string.IsNullOrWhiteSpace(_itemNameBox.Text))
                    {
                        _itemNameBox.Text = ConfigStore.CleanDisplayName(fbd.SelectedPath);
                    }
                }
            }
        }

        private void PickSubItemIcon()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose Sub-Item Custom Icon",
                Filter = "Icon & Image Files (*.png;*.jpg;*.jpeg;*.ico)|*.png;*.jpg;*.jpeg;*.ico|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                string slugSeed = !string.IsNullOrWhiteSpace(_itemNameBox.Text)
                    ? "item-" + _itemNameBox.Text
                    : "item-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                string rel = CopyIconToIconsFolder(dlg.FileName, slugSeed);
                if (!string.IsNullOrWhiteSpace(rel))
                {
                    _itemFormCustomIconPath = rel;
                    UpdateSubItemIconPreviewBox();
                }
            }
        }

        private void SubmitSubItemForm()
        {
            DockCategory selectedCat = FindCategoryById(_selectedCategoryId);
            if (selectedCat == null || !string.IsNullOrWhiteSpace(selectedCat.DirectActionPath)) return;

            string path = (_itemPathBox.Text ?? "").Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show("Please enter or browse a file, folder, or URL path.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                _itemPathBox.Focus();
                return;
            }

            if (ContainsItemPath(selectedCat, path))
            {
                MessageBox.Show("This path is already in '" + selectedCat.Name + "'.", _appTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string name = (_itemNameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = DeriveNameFromPath(path);
            }

            selectedCat.Items.Add(new DockItem
            {
                Name = name,
                Path = path,
                CustomIconPath = _itemFormCustomIconPath
            });
            SaveConfig();

            _itemNameBox.Text = "";
            _itemPathBox.Text = "";
            _itemFormCustomIconPath = null;
            UpdateSubItemIconPreviewBox();

            RebuildCategoriesList();
            RebuildRightColumn();
        }

        private void OnRightCardDragOver(object sender, DragEventArgs e)
        {
            DockCategory selectedCat = FindCategoryById(_selectedCategoryId);
            if (selectedCat != null &&
                string.IsNullOrWhiteSpace(selectedCat.DirectActionPath) &&
                e.Data != null &&
                e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                if (_rightCard != null) _rightCard.BorderBrush = BrushOf(ColAccent);
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnRightCardDrop(object sender, DragEventArgs e)
        {
            if (_rightCard != null) _rightCard.BorderBrush = BrushOf(ColCardBorder);

            DockCategory selectedCat = FindCategoryById(_selectedCategoryId);
            if (selectedCat == null || !string.IsNullOrWhiteSpace(selectedCat.DirectActionPath)) return;
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;

            string[] dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (dropped == null || dropped.Length == 0) return;

            bool changed = false;
            foreach (string rawPath in dropped)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) continue;
                string p = rawPath.Trim();
                if (ContainsItemPath(selectedCat, p)) continue;

                selectedCat.Items.Add(new DockItem
                {
                    Name = DeriveNameFromPath(p),
                    Path = p
                });
                changed = true;
            }

            if (changed)
            {
                SaveConfig();
                RebuildCategoriesList();
                RebuildRightColumn();
            }
        }

        private void UpdateCategoryIconPreviewBox()
        {
            if (_catIconPreviewBox == null) return;
            string resolved = ResolvePath(_catFormCustomIconPath);
            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
            {
                BitmapSource bmp = LoadBitmap(resolved);
                if (bmp != null)
                {
                    _catIconPreviewBox.Child = new Image
                    {
                        Source = bmp,
                        Width = 30,
                        Height = 30,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    return;
                }
            }

            _catIconPreviewBox.Child = new TextBlock
            {
                Text = "\uE8F1",
                FontFamily = IconFont,
                FontSize = 18,
                Foreground = BrushOf(ColTextMuted),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private void UpdateSubItemIconPreviewBox()
        {
            if (_itemIconPreviewBox == null || _itemIconClearBtn == null) return;
            string resolved = ResolvePath(_itemFormCustomIconPath);
            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
            {
                BitmapSource bmp = LoadBitmap(resolved);
                if (bmp != null)
                {
                    _itemIconPreviewBox.Child = new Image
                    {
                        Source = bmp,
                        Width = 18,
                        Height = 18,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    _itemIconPreviewBox.Visibility = Visibility.Visible;
                    _itemIconClearBtn.Visibility = Visibility.Visible;
                    return;
                }
            }

            _itemIconPreviewBox.Child = null;
            _itemIconPreviewBox.Visibility = Visibility.Collapsed;
            _itemIconClearBtn.Visibility = Visibility.Collapsed;
        }

        private UIElement BuildCategoryIconVisual(DockCategory cat, double size)
        {
            string iconPath = ResolveCategoryIconPath(cat);
            if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
            {
                BitmapSource bmp = LoadBitmap(iconPath);
                if (bmp != null)
                {
                    return new Image
                    {
                        Source = bmp,
                        Width = size,
                        Height = size,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
            }

            if (cat != null && !string.IsNullOrWhiteSpace(cat.FolderPath))
            {
                BitmapSource folderBmp = IconExtractor.TryExtractFolderCustomIcon(cat.FolderPath);
                if (folderBmp != null)
                {
                    return new Image
                    {
                        Source = folderBmp,
                        Width = size,
                        Height = size,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
            }

            Color glyphColor = ColAccent;
            if (cat != null && !string.IsNullOrWhiteSpace(cat.AccentHex))
            {
                try
                {
                    glyphColor = (Color)ColorConverter.ConvertFromString(cat.AccentHex);
                }
                catch
                {
                    glyphColor = ColAccent;
                }
            }

            return new TextBlock
            {
                Text = cat != null && !string.IsNullOrWhiteSpace(cat.Glyph) ? cat.Glyph : "\uE8F1",
                FontFamily = IconFont,
                FontSize = Math.Max(14, size * 0.68),
                Foreground = BrushOf(glyphColor),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private UIElement BuildSubItemIconVisual(DockItem item, double size)
        {
            if (item != null)
            {
                string resolvedCustom = ResolvePath(item.CustomIconPath);
                BitmapSource bmp = IconExtractor.GetIcon(item.Path, resolvedCustom);
                if (bmp != null)
                {
                    return new Image
                    {
                        Source = bmp,
                        Width = size,
                        Height = size,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
            }

            bool isUrl = item != null && IconExtractor.IsWebUrl(item.Path);
            return new TextBlock
            {
                Text = isUrl ? "\uE774" : "\uE7C3",
                FontFamily = IconFont,
                FontSize = Math.Max(13, size * 0.66),
                Foreground = BrushOf(ColTextMuted),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private string ResolveCategoryIconPath(DockCategory cat)
        {
            if (cat == null) return null;
            string custom = ResolvePath(cat.CustomIconPath);
            if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            {
                return custom;
            }

            string appDir = GetAppDir();
            string iconsDir = Path.Combine(appDir, "icons");
            if (!Directory.Exists(iconsDir)) return null;

            string[] candidates = new string[]
            {
                Path.Combine(iconsDir, (cat.Id ?? "") + ".png"),
                Path.Combine(iconsDir, MakeSafeSlug(cat.Name) + ".png")
            };
            foreach (string c in candidates)
            {
                if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c;
            }
            return null;
        }

        private BitmapSource LoadBitmap(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath)) return null;

            BitmapSource cached;
            if (_imageCache.TryGetValue(fullPath, out cached)) return cached;

            try
            {
                string ext = Path.GetExtension(fullPath).ToLowerInvariant();
                if (ext == ".ico")
                {
                    BitmapSource icoBmp = IconExtractor.GetIcon(fullPath, fullPath);
                    if (icoBmp != null)
                    {
                        _imageCache[fullPath] = icoBmp;
                        return icoBmp;
                    }
                }

                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = fs;
                    bi.EndInit();
                    bi.Freeze();
                    _imageCache[fullPath] = bi;
                    return bi;
                }
            }
            catch
            {
                return null;
            }
        }

        private string CopyIconToIconsFolder(string sourcePath, string slugSeed)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath)) return null;

            try
            {
                string appDir = GetAppDir();
                string iconsDir = Path.Combine(appDir, "icons");
                Directory.CreateDirectory(iconsDir);

                string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
                if (string.IsNullOrEmpty(ext)) ext = ".png";

                string safeSlug = MakeSafeSlug(slugSeed);
                if (string.IsNullOrEmpty(safeSlug))
                {
                    safeSlug = "icon-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                }

                string destPath = Path.Combine(iconsDir, safeSlug + ext);
                if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(sourcePath, destPath, true);
                }

                _imageCache.Remove(destPath);
                return "icons\\" + safeSlug + ext;
            }
            catch
            {
                return sourcePath;
            }
        }

        private static string GetAppDir()
        {
            string dir = Path.GetDirectoryName(typeof(ControlCenterWindow).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            return dir;
        }

        private static string ResolvePath(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return null;
            if (Path.IsPathRooted(p)) return p;
            return Path.Combine(GetAppDir(), p);
        }

        private static string MakeSafeSlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            StringBuilder sb = new StringBuilder();
            bool lastDash = false;
            string lower = raw.Trim().ToLowerInvariant();
            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    lastDash = false;
                }
                else if (c == ' ' || c == '-' || c == '_')
                {
                    if (sb.Length > 0 && !lastDash)
                    {
                        sb.Append('-');
                        lastDash = true;
                    }
                }
            }
            return sb.ToString().Trim('-');
        }

        private string GenerateUniqueCategoryId(string name)
        {
            string baseSlug = MakeSafeSlug(name);
            if (string.IsNullOrEmpty(baseSlug)) baseSlug = "category";

            string candidate = baseSlug;
            int n = 2;
            while (FindCategoryById(candidate) != null)
            {
                candidate = baseSlug + "-" + n;
                n++;
            }
            return candidate;
        }

        private DockCategory FindCategoryById(string id)
        {
            if (string.IsNullOrEmpty(id) || _config == null || _config.Categories == null) return null;
            foreach (DockCategory c in _config.Categories)
            {
                if (c != null && string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return c;
                }
            }
            return null;
        }

        private static bool ContainsItemPath(DockCategory cat, string path)
        {
            if (cat == null || cat.Items == null || string.IsNullOrWhiteSpace(path)) return false;
            foreach (DockItem item in cat.Items)
            {
                if (item != null && string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string DeriveNameFromPath(string path)
        {
            if (IconExtractor.IsWebUrl(path))
            {
                try
                {
                    return new Uri(path).Host.Replace("www.", "");
                }
                catch
                {
                    return "Link";
                }
            }
            string clean = ConfigStore.CleanDisplayName(path);
            return string.IsNullOrWhiteSpace(clean) ? path : clean;
        }

        private void SaveConfig()
        {
            if (_config == null) return;
            try
            {
                ConfigStore.Save(_config);
                if (_onConfigSaved != null) _onConfigSaved();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save configuration:\n" + ex.Message, _appTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SyncFooterCheckboxes();
            }
        }

        // UI Element Helpers
        private void BuildDarkScrollBarStyle()
        {
            const string xaml =
                "<Style xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"ScrollBar\">" +
                "<Setter Property=\"Width\" Value=\"8\"/>" +
                "<Setter Property=\"MinWidth\" Value=\"8\"/>" +
                "<Setter Property=\"Background\" Value=\"Transparent\"/>" +
                "<Setter Property=\"Template\">" +
                "<Setter.Value>" +
                "<ControlTemplate TargetType=\"ScrollBar\">" +
                "<Grid Background=\"Transparent\">" +
                "<Track x:Name=\"PART_Track\" IsDirectionReversed=\"True\">" +
                "<Track.DecreaseRepeatButton><RepeatButton Command=\"ScrollBar.PageUpCommand\" Opacity=\"0\" IsHitTestVisible=\"False\"/></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command=\"ScrollBar.PageDownCommand\" Opacity=\"0\" IsHitTestVisible=\"False\"/></Track.IncreaseRepeatButton>" +
                "<Track.Thumb>" +
                "<Thumb>" +
                "<Thumb.Template>" +
                "<ControlTemplate TargetType=\"Thumb\">" +
                "<Border x:Name=\"ThumbPill\" Background=\"#363E4E\" CornerRadius=\"3\" Margin=\"1,2,1,2\"/>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsMouseOver\" Value=\"True\">" +
                "<Setter TargetName=\"ThumbPill\" Property=\"Background\" Value=\"#4E5A70\"/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>" +
                "</Thumb.Template>" +
                "</Thumb>" +
                "</Track.Thumb>" +
                "</Track>" +
                "</Grid>" +
                "</ControlTemplate>" +
                "</Setter.Value>" +
                "</Setter>" +
                "</Style>";

            try
            {
                Style sbStyle = System.Windows.Markup.XamlReader.Parse(xaml) as Style;
                if (sbStyle != null)
                {
                    Resources[typeof(ScrollBar)] = sbStyle;
                    if (_rootBorder != null)
                    {
                        _rootBorder.Resources[typeof(ScrollBar)] = sbStyle;
                    }
                }
            }
            catch
            {
                // Fall back to default scrollbar style if XAML parse fails
            }
        }

        private static SolidColorBrush BrushOf(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static TextBlock CreateFieldLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = BrushOf(ColTextMuted),
                FontFamily = UiFont,
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 3)
            };
        }

        private static TextBox CreateTextBox(string initialText)
        {
            TextBox tb = new TextBox
            {
                Height = 28,
                Background = BrushOf(ColInputBg),
                Foreground = BrushOf(ColTextPrimary),
                CaretBrush = BrushOf(ColTextPrimary),
                SelectionBrush = BrushOf(ColAccent),
                BorderBrush = BrushOf(ColInputBorder),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 0, 8, 0),
                FontFamily = UiFont,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center,
                Text = initialText ?? ""
            };

            ControlTemplate tpl = new ControlTemplate(typeof(TextBox));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "TxtBorder";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));

            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
            sv.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(sv);
            tpl.VisualTree = border;

            Trigger focusTrig = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focusTrig.Setters.Add(new Setter(Border.BorderBrushProperty, BrushOf(ColAccent), "TxtBorder"));
            tpl.Triggers.Add(focusTrig);

            tb.Template = tpl;
            return tb;
        }

        private static Button CreateButton(string label, bool primary, double height, Thickness padding)
        {
            Color normalBg = primary ? ColAccent : ColInputBg;
            Color hoverBg = primary ? ColAccentHover : ColRowHoverBg;
            Color borderCol = primary ? ColAccent : ColInputBorder;

            Button btn = new Button
            {
                Content = label,
                Height = height,
                Padding = padding,
                Background = BrushOf(normalBg),
                Foreground = BrushOf(primary ? Colors.White : ColTextPrimary),
                BorderBrush = BrushOf(borderCol),
                BorderThickness = new Thickness(primary ? 0 : 1),
                FontFamily = UiFont,
                FontSize = 12,
                FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
                Cursor = Cursors.Hand,
                Focusable = false
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "BtnBorder";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, BrushOf(hoverBg), "BtnBorder"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private static Button CreateSmallIconButton(string glyph, string tooltip)
        {
            Button btn = new Button
            {
                Width = 24,
                Height = 24,
                ToolTip = tooltip,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Focusable = false,
                Content = new TextBlock
                {
                    Text = glyph,
                    FontFamily = IconFont,
                    FontSize = 11.5,
                    Foreground = BrushOf(ColTextMuted),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.Name = "IconBtnBorder";
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;

            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, BrushOf(Color.FromRgb(0x32, 0x39, 0x49)), "IconBtnBorder"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private static CheckBox CreateCheckBox(string label)
        {
            CheckBox cb = new CheckBox
            {
                Content = new TextBlock
                {
                    Text = label,
                    Foreground = BrushOf(ColTextPrimary),
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                },
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Focusable = false
            };

            ControlTemplate tpl = new ControlTemplate(typeof(CheckBox));
            FrameworkElementFactory stack = new FrameworkElementFactory(typeof(StackPanel));
            stack.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            stack.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border));
            box.Name = "CheckBoxBorder";
            box.SetValue(FrameworkElement.WidthProperty, 16.0);
            box.SetValue(FrameworkElement.HeightProperty, 16.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            box.SetValue(Border.BackgroundProperty, BrushOf(ColInputBg));
            box.SetValue(Border.BorderBrushProperty, BrushOf(Color.FromRgb(0x3E, 0x46, 0x59)));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 7, 0));
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory checkGlyph = new FrameworkElementFactory(typeof(TextBlock));
            checkGlyph.Name = "CheckGlyph";
            checkGlyph.SetValue(TextBlock.TextProperty, "\uE73E");
            checkGlyph.SetValue(TextBlock.FontFamilyProperty, IconFont);
            checkGlyph.SetValue(TextBlock.FontSizeProperty, 10.0);
            checkGlyph.SetValue(TextBlock.ForegroundProperty, Brushes.White);
            checkGlyph.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            checkGlyph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            checkGlyph.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(checkGlyph);

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            stack.AppendChild(box);
            stack.AppendChild(cp);
            tpl.VisualTree = stack;

            Trigger checkedTrig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, BrushOf(ColAccent), "CheckBoxBorder"));
            checkedTrig.Setters.Add(new Setter(Border.BorderBrushProperty, BrushOf(ColAccent), "CheckBoxBorder"));
            checkedTrig.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckGlyph"));
            tpl.Triggers.Add(checkedTrig);

            Trigger hoverTrig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrig.Setters.Add(new Setter(Border.BorderBrushProperty, BrushOf(ColAccentHover), "CheckBoxBorder"));
            tpl.Triggers.Add(hoverTrig);

            cb.Template = tpl;
            return cb;
        }

        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;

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

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

        private static void MoveToRecycleBin(string path)
        {
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = path + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT
            };
            int rc = SHFileOperation(ref op);
            if (rc != 0)
            {
                throw new IOException("Could not move item to Recycle Bin (error code " + rc + ").");
            }
        }
    }
}
