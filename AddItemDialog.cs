using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace EdgeDock
{
    internal sealed class WpfWin32Window : System.Windows.Forms.IWin32Window
    {
        private readonly IntPtr _handle;

        public WpfWin32Window(Window wpfWindow)
        {
            _handle = wpfWindow != null ? new WindowInteropHelper(wpfWindow).Handle : IntPtr.Zero;
        }

        public IntPtr Handle { get { return _handle; } }
    }
    public static class DialogTheme
    {
        public static Brush CardBg()
        {
            return new SolidColorBrush(Color.FromArgb(245, 18, 21, 30));
        }

        public static Brush CardBorder()
        {
            return new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));
        }

        public static Brush InputBg()
        {
            return new SolidColorBrush(Color.FromArgb(255, 28, 32, 46));
        }

        public static Brush BtnBg()
        {
            return new SolidColorBrush(Color.FromArgb(255, 36, 42, 60));
        }

        public static Brush PrimaryBtnBg()
        {
            return new SolidColorBrush(Color.FromArgb(255, 56, 189, 248));
        }

        public static TextBox CreateTextBox(string placeholder)
        {
            TextBox tb = new TextBox
            {
                Background = InputBg(),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 12.5,
                Text = placeholder ?? ""
            };
            return tb;
        }

        public static Button CreateActionButton(string label, bool primary)
        {
            Button btn = new Button
            {
                Content = label,
                Foreground = primary ? new SolidColorBrush(Color.FromRgb(10, 14, 23)) : Brushes.White,
                Background = primary ? PrimaryBtnBg() : BtnBg(),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(14, 8, 14, 8),
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 12.5,
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;
            btn.Template = tpl;
            return btn;
        }
    }

    public class AddItemDialog : Window
    {
        public DockItem ResultItem { get; private set; }

        private TextBox _nameBox;
        private TextBox _urlBox;
        private string _pickedPath;

        public AddItemDialog(string categoryName)
        {
            Title = "Add to " + categoryName;
            Width = 390;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;

            SourceInitialized += delegate
            {
                if (Owner != null) Topmost = Owner.Topmost;
            };

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    DialogResult = false;
                    Close();
                }
                else if (e.Key == Key.Enter && Keyboard.FocusedElement == _urlBox)
                {
                    e.Handled = true;
                    AddUrl();
                }
            };

            Border root = new Border
            {
                Background = DialogTheme.CardBg(),
                BorderBrush = DialogTheme.CardBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(18),
                Margin = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 24,
                    ShadowDepth = 0,
                    Opacity = 0.65,
                    Color = Colors.Black
                }
            };
            root.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            StackPanel stack = new StackPanel();

            Grid header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            header.Children.Add(new TextBlock
            {
                Text = "Add Item to " + categoryName,
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI Variable Display"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            Button closeBtn = new Button
            {
                Content = "\uE711",
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 210)),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate { DialogResult = false; Close(); };
            header.Children.Add(closeBtn);
            stack.Children.Add(header);

            stack.Children.Add(new TextBlock
            {
                Text = "Custom Name (optional for files/folders)",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 178, 200)),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 5)
            });
            _nameBox = DialogTheme.CreateTextBox("");
            _nameBox.MaxLength = 120;
            _nameBox.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(_nameBox);

            Button pickFileBtn = DialogTheme.CreateActionButton("Pick App, File, or Shortcut (.lnk / .exe / .pdf)", false);
            pickFileBtn.Margin = new Thickness(0, 0, 0, 8);
            pickFileBtn.Click += delegate { PickFile(); };
            stack.Children.Add(pickFileBtn);

            Button pickFolderBtn = DialogTheme.CreateActionButton("Pick Folder", false);
            pickFolderBtn.Margin = new Thickness(0, 0, 0, 14);
            pickFolderBtn.Click += delegate { PickFolder(); };
            stack.Children.Add(pickFolderBtn);

            Border sep = new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
                Margin = new Thickness(0, 0, 0, 12)
            };
            stack.Children.Add(sep);

            stack.Children.Add(new TextBlock
            {
                Text = "Or Add Website URL",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 178, 200)),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 5)
            });

            Grid urlRow = new Grid();
            urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _urlBox = DialogTheme.CreateTextBox("https://");
            _urlBox.MaxLength = 2048;
            _urlBox.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(_urlBox, 0);
            urlRow.Children.Add(_urlBox);

            Button addUrlBtn = DialogTheme.CreateActionButton("Add URL", true);
            addUrlBtn.Click += delegate { AddUrl(); };
            Grid.SetColumn(addUrlBtn, 1);
            urlRow.Children.Add(addUrlBtn);

            stack.Children.Add(urlRow);

            root.Child = stack;
            Content = root;
        }

        private void PickFile()
        {
            using (System.Windows.Forms.OpenFileDialog ofd = new System.Windows.Forms.OpenFileDialog())
            {
                ofd.Title = "Select App, Shortcut (.lnk), or File";
                ofd.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                ofd.DereferenceLinks = false; // Keep .lnk path + PWA args + .ico intact!
                ofd.Filter = "All Files (*.*)|*.*|Shortcuts (*.lnk)|*.lnk|Programs (*.exe;*.bat)|*.exe;*.bat";
                bool prevTop = Topmost;
                Topmost = false;
                System.Windows.Forms.DialogResult dr;
                try
                {
                    dr = ofd.ShowDialog(new WpfWin32Window(this));
                }
                finally
                {
                    Topmost = prevTop;
                }
                if (dr == System.Windows.Forms.DialogResult.OK)
                {
                    _pickedPath = ofd.FileName;
                    string name = string.IsNullOrWhiteSpace(_nameBox.Text)
                        ? ConfigStore.CleanDisplayName(_pickedPath)
                        : _nameBox.Text.Trim();
                    ResultItem = new DockItem { Name = name, Path = _pickedPath };
                    DialogResult = true;
                    Close();
                }
            }
        }

        private void PickFolder()
        {
            using (System.Windows.Forms.FolderBrowserDialog fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.Description = "Select a folder to add";
                fbd.SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                bool prevTop = Topmost;
                Topmost = false;
                System.Windows.Forms.DialogResult dr;
                try
                {
                    dr = fbd.ShowDialog(new WpfWin32Window(this));
                }
                finally
                {
                    Topmost = prevTop;
                }
                if (dr == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                {
                    _pickedPath = fbd.SelectedPath;
                    string name = string.IsNullOrWhiteSpace(_nameBox.Text)
                        ? ConfigStore.CleanDisplayName(_pickedPath)
                        : _nameBox.Text.Trim();
                    ResultItem = new DockItem { Name = name, Path = _pickedPath };
                    DialogResult = true;
                    Close();
                }
            }
        }

        private void AddUrl()
        {
            string url = (_urlBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(url) || string.Equals(url, "https://", StringComparison.OrdinalIgnoreCase) || string.Equals(url, "http://", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Please enter a valid website URL.", "Dockly", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (url.IndexOf("://", StringComparison.Ordinal) < 0 && url.IndexOf(':') < 0)
            {
                url = "https://" + url;
            }

            Uri parsed;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsed) ||
                (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrWhiteSpace(parsed.Host))
            {
                MessageBox.Show(this, "Please enter a valid http:// or https:// website URL.", "Dockly", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            url = parsed.AbsoluteUri;
            string name = (_nameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                name = parsed.Host ?? "Link";
                if (name.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                {
                    name = name.Substring(4);
                }
                if (string.IsNullOrWhiteSpace(name)) name = "Link";
            }

            ResultItem = new DockItem { Name = name, Path = url };
            DialogResult = true;
            Close();
        }
    }

    public class AddCategoryDialog : Window
    {
        public DockCategory ResultCategory { get; private set; }

        private TextBox _nameBox;
        private TextBlock _folderLabel;
        private string _linkedFolder;
        private string _selectedGlyph = "\uE8F1";
        private string _selectedAccent = "#5CE1E6";

        private static readonly string[] Glyphs = new string[]
        {
            "\uE736", // Book / Study
            "\uE8F1", // Folder / Workspace
            "\uE99A", // Robot / AI
            "\uE714", // Video / Media
            "\uE774", // Web / Globe
            "\uE71D", // Apps / All Apps
            "\uE7FC", // Gaming / Tools
            "\uE713"  // Settings / System
        };

        private static readonly string[] Accents = new string[]
        {
            "#5CE1E6",
            "#A78BFA",
            "#34D399",
            "#FBBF24",
            "#F472B6",
            "#60A5FA"
        };

        public AddCategoryDialog()
        {
            Title = "New Dock Section";
            Width = 390;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;

            SourceInitialized += delegate
            {
                if (Owner != null) Topmost = Owner.Topmost;
            };

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    DialogResult = false;
                    Close();
                }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    Submit();
                }
            };

            Border root = new Border
            {
                Background = DialogTheme.CardBg(),
                BorderBrush = DialogTheme.CardBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(18),
                Margin = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 24,
                    ShadowDepth = 0,
                    Opacity = 0.65,
                    Color = Colors.Black
                }
            };
            root.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            StackPanel stack = new StackPanel();

            Grid header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            header.Children.Add(new TextBlock
            {
                Text = "Create New Dock Icon",
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI Variable Display"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold
            });
            Button closeBtn = new Button
            {
                Content = "\uE711",
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 210)),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand
            };
            closeBtn.Click += delegate { DialogResult = false; Close(); };
            header.Children.Add(closeBtn);
            stack.Children.Add(header);

            stack.Children.Add(new TextBlock
            {
                Text = "Name",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 178, 200)),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 5)
            });
            _nameBox = DialogTheme.CreateTextBox("");
            _nameBox.MaxLength = 120;
            _nameBox.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(_nameBox);

            stack.Children.Add(new TextBlock
            {
                Text = "Icon",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 178, 200)),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 6)
            });

            WrapPanel glyphRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            Border[] glyphBorders = new Border[Glyphs.Length];
            for (int i = 0; i < Glyphs.Length; i++)
            {
                int idx = i;
                string g = Glyphs[i];
                Border gb = new Border
                {
                    Width = 38,
                    Height = 38,
                    CornerRadius = new CornerRadius(10),
                    Margin = new Thickness(0, 0, 6, 6),
                    Background = i == 1 ? new SolidColorBrush(Color.FromArgb(65, 92, 225, 230)) : DialogTheme.InputBg(),
                    BorderThickness = new Thickness(1),
                    BorderBrush = i == 1 ? Brushes.White : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = g,
                        FontFamily = new FontFamily("Segoe Fluent Icons"),
                        FontSize = 17,
                        Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                gb.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _selectedGlyph = g;
                    for (int k = 0; k < glyphBorders.Length; k++)
                    {
                        glyphBorders[k].BorderBrush = k == idx
                            ? Brushes.White
                            : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                        glyphBorders[k].Background = k == idx
                            ? new SolidColorBrush(Color.FromArgb(65, 92, 225, 230))
                            : DialogTheme.InputBg();
                    }
                };
                glyphBorders[i] = gb;
                glyphRow.Children.Add(gb);
            }
            stack.Children.Add(glyphRow);

            stack.Children.Add(new TextBlock
            {
                Text = "Glow Color",
                Foreground = new SolidColorBrush(Color.FromRgb(165, 178, 200)),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 6)
            });

            WrapPanel colorRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            Border[] colorBorders = new Border[Accents.Length];
            for (int i = 0; i < Accents.Length; i++)
            {
                int idx = i;
                string hex = Accents[i];
                Color c = (Color)ColorConverter.ConvertFromString(hex);
                Border cb = new Border
                {
                    Width = 26,
                    Height = 26,
                    CornerRadius = new CornerRadius(13),
                    Margin = new Thickness(0, 0, 8, 4),
                    Background = new SolidColorBrush(c),
                    BorderThickness = new Thickness(i == 0 ? 2 : 0),
                    BorderBrush = Brushes.White,
                    Cursor = Cursors.Hand
                };
                cb.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _selectedAccent = hex;
                    for (int k = 0; k < colorBorders.Length; k++)
                    {
                        colorBorders[k].BorderThickness = new Thickness(k == idx ? 2 : 0);
                    }
                };
                colorBorders[i] = cb;
                colorRow.Children.Add(cb);
            }
            stack.Children.Add(colorRow);

            Button linkFolderBtn = DialogTheme.CreateActionButton("Optional: Link Existing Folder (Auto-show contents)", false);
            linkFolderBtn.Margin = new Thickness(0, 0, 0, 6);
            linkFolderBtn.Click += delegate { PickLinkedFolder(); };
            stack.Children.Add(linkFolderBtn);

            _folderLabel = new TextBlock
            {
                Text = "No linked folder (you can add items with + later)",
                Foreground = new SolidColorBrush(Color.FromRgb(140, 152, 175)),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 14)
            };
            stack.Children.Add(_folderLabel);

            Button createBtn = DialogTheme.CreateActionButton("Create Icon", true);
            createBtn.Click += delegate { Submit(); };
            stack.Children.Add(createBtn);

            root.Child = stack;
            Content = root;
        }

        private void PickLinkedFolder()
        {
            using (System.Windows.Forms.FolderBrowserDialog fbd = new System.Windows.Forms.FolderBrowserDialog())
            {
                fbd.Description = "Select folder to mirror in this category";
                fbd.SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                bool prevTop = Topmost;
                Topmost = false;
                System.Windows.Forms.DialogResult dr;
                try
                {
                    dr = fbd.ShowDialog(new WpfWin32Window(this));
                }
                finally
                {
                    Topmost = prevTop;
                }
                if (dr == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                {
                    _linkedFolder = fbd.SelectedPath;
                    _folderLabel.Text = "Linked: " + _linkedFolder;
                    if (string.IsNullOrWhiteSpace(_nameBox.Text))
                    {
                        _nameBox.Text = ConfigStore.CleanDisplayName(_linkedFolder);
                    }
                }
            }
        }

        private void Submit()
        {
            string name = (_nameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "Please enter a name.", "Dockly", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ResultCategory = new DockCategory
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                Glyph = _selectedGlyph,
                AccentHex = _selectedAccent,
                FolderPath = _linkedFolder
            };
            DialogResult = true;
            Close();
        }
    }

    public class RenameDialog : Window
    {
        public string NewName { get; private set; }
        private TextBox _box;

        public RenameDialog(string currentName)
        {
            Title = "Rename";
            Width = 340;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;

            SourceInitialized += delegate
            {
                if (Owner != null) Topmost = Owner.Topmost;
            };

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    DialogResult = false;
                    Close();
                }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    Confirm();
                }
            };

            Border root = new Border
            {
                Background = DialogTheme.CardBg(),
                BorderBrush = DialogTheme.CardBorder(),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16),
                Margin = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 22,
                    ShadowDepth = 0,
                    Opacity = 0.65,
                    Color = Colors.Black
                }
            };

            StackPanel stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = "Rename",
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI Variable Display"),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10)
            });

            _box = DialogTheme.CreateTextBox(currentName);
            _box.MaxLength = 120;
            _box.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(_box);

            StackPanel btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Button cancelBtn = DialogTheme.CreateActionButton("Cancel", false);
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            cancelBtn.Click += delegate { DialogResult = false; Close(); };
            Button saveBtn = DialogTheme.CreateActionButton("Save", true);
            saveBtn.Click += delegate { Confirm(); };
            btns.Children.Add(cancelBtn);
            btns.Children.Add(saveBtn);
            stack.Children.Add(btns);

            root.Child = stack;
            Content = root;
            Loaded += delegate { _box.Focus(); _box.SelectAll(); };
        }

        private void Confirm()
        {
            string val = (_box.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(val)) return;
            NewName = val;
            DialogResult = true;
            Close();
        }
    }
}
