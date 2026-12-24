using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace CopilotRadial
{
    internal sealed class ConfirmDialog : Window
    {
        private bool _confirmed;

        private ConfirmDialog(Palette p, string title, string message, string confirmText, bool danger)
        {
            Title = title;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            Width = 442;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = Ui.FontUi;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            Border card = new Border();
            card.Margin = new Thickness(22);
            card.CornerRadius = new CornerRadius(16);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(p.IsDark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(206, 255, 255, 255));
            card.Background = new SolidColorBrush(p.IsDark
                ? Color.FromArgb(252, 26, 27, 31)
                : Color.FromArgb(252, 253, 253, 255));
            Ui.SetShadow(card, Colors.Black, 30, 5, p.IsDark ? 0.45 : 0.20);
            card.Padding = new Thickness(24, 22, 24, 18);

            StackPanel content = new StackPanel();
            TextBlock heading = Ui.Text(title, 15, p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            heading.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(heading);
            TextBlock body = Ui.Text(message, 13, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            body.TextWrapping = TextWrapping.Wrap;
            body.LineHeight = 19;
            body.Margin = new Thickness(0, 9, 0, 0);
            content.Children.Add(body);

            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 22, 0, 0);
            ModernButton cancel = new ModernButton(p, "取消", false);
            cancel.Height = 36;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += delegate { _confirmed = false; Close(); };
            buttons.Children.Add(cancel);
            ModernButton ok = new ModernButton(p, confirmText, !danger, danger);
            ok.Height = 36;
            ok.Click += delegate { _confirmed = true; Close(); };
            buttons.Children.Add(ok);
            content.Children.Add(buttons);

            card.Child = content;
            Content = card;

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; _confirmed = false; Close(); }
                else if (e.Key == Key.Enter) { e.Handled = true; _confirmed = true; Close(); }
            };
            card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch { }
                }
            };

            Loaded += delegate
            {
                if (danger) cancel.Focus();
                else ok.Focus();
            };
        }

        public static bool Show(Window owner, Palette p, string title, string message, string confirmText, bool danger)
        {
            ConfirmDialog d = new ConfirmDialog(p, title, message, confirmText, danger);
            if (owner != null && owner.IsVisible) d.Owner = owner;
            else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            d.ShowDialog();
            return d._confirmed;
        }
    }

    internal sealed class ManualAgentDialog : Window
    {
        private readonly IAppHost _host;
        private readonly Palette _p;
        private readonly TextField _name;
        private readonly TextField _target;
        private readonly TextField _args;
        private readonly TextField _workDir;
        private readonly TextBlock _error;
        private readonly Border _iconPreview;
        private readonly List<Border> _categoryButtons = new List<Border>();
        private readonly List<TextBlock> _categoryTexts = new List<TextBlock>();
        private string _category = "assistant";
        private string _iconPath;
        private bool _busy;
        private FrameworkElement _shakeTarget;

        public AgentConfig Result;

        public ManualAgentDialog(IAppHost host, Palette p)
        {
            _host = host;
            _p = AppSkin.Console(p);
            Title = "添加智能体";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            Width = 610;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = Ui.FontUi;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            Rect work = SystemParameters.WorkArea;
            MaxHeight = Math.Max(480, work.Height - 70);

            Border card = new Border();
            card.Margin = new Thickness(24);
            card.CornerRadius = new CornerRadius(18);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(p.IsDark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(206, 255, 255, 255));
            card.Background = new SolidColorBrush(p.IsDark
                ? Color.FromArgb(252, 26, 27, 31)
                : Color.FromArgb(252, 253, 253, 255));
            Ui.SetShadow(card, Colors.Black, 34, 6, p.IsDark ? 0.45 : 0.20);

            Grid shell = new Grid();
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            card.Child = shell;

            // Header
            Grid header = new Grid();
            header.Height = 54;
            header.Margin = new Thickness(24, 4, 16, 0);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel headText = new StackPanel();
            headText.VerticalAlignment = VerticalAlignment.Center;
            headText.Children.Add(Ui.Text("添加智能体", 16, p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay));
            TextBlock headSub = Ui.Text("手动登记一个本机程序或启动链接", 11.5, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            headSub.Margin = new Thickness(0, 2, 0, 0);
            headText.Children.Add(headSub);
            header.Children.Add(headText);
            Border close = DialogButton(p, "", false, delegate { Close(); });
            close.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(close, 1);
            header.Children.Add(close);
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch { }
                }
            };
            Grid.SetRow(header, 0);
            shell.Children.Add(header);

            // Body
            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Margin = new Thickness(24, 2, 24, 0);
            scroll.MaxHeight = Math.Max(300, work.Height - 270);
            StackPanel body = new StackPanel();
            body.Margin = new Thickness(0, 0, 3, 0);
            scroll.Content = body;
            Grid.SetRow(scroll, 1);
            shell.Children.Add(scroll);

            body.Children.Add(FieldLabel("显示名称"));
            _name = new TextField(p, "例如：ChatGPT", "", false);
            body.Children.Add(_name.Root);

            body.Children.Add(FieldLabel("启动目标"));
            Grid targetRow = new Grid();
            targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _target = new TextField(p, "选择 exe / lnk，或输入协议链接、AUMID", "", false);
            _target.Root.Margin = new Thickness(0, 0, 8, 0);
            targetRow.Children.Add(_target.Root);
            ModernButton browse = new ModernButton(p, "浏览…", false);
            browse.Height = 38;
            browse.VerticalAlignment = VerticalAlignment.Center;
            browse.Click += delegate { BrowseTarget(); };
            Grid.SetColumn(browse, 1);
            targetRow.Children.Add(browse);
            body.Children.Add(targetRow);
            TextBlock targetHint = Ui.Text("支持 .exe / .lnk / .bat / 协议链接（如 chatgpt://）。", 11.5, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            targetHint.Margin = new Thickness(1, 5, 0, 0);
            body.Children.Add(targetHint);

            Grid twoCol = new Grid();
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            StackPanel argsCol = new StackPanel();
            argsCol.Children.Add(FieldLabel("启动参数（可选）"));
            _args = new TextField(p, "--new-window", "", false);
            argsCol.Children.Add(_args.Root);
            twoCol.Children.Add(argsCol);
            StackPanel workCol = new StackPanel();
            workCol.Children.Add(FieldLabel("工作目录（可选）"));
            Grid workRow = new Grid();
            workRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            workRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _workDir = new TextField(p, "默认与程序同目录", "", false);
            _workDir.Root.Margin = new Thickness(0, 0, 6, 0);
            workRow.Children.Add(_workDir.Root);
            Border pickDir = DialogButton(p, "", false, delegate { BrowseWorkDir(); });
            pickDir.Width = 36;
            pickDir.Height = 38;
            pickDir.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(pickDir, 1);
            workRow.Children.Add(pickDir);
            workCol.Children.Add(workRow);
            Grid.SetColumn(workCol, 2);
            twoCol.Children.Add(workCol);
            body.Children.Add(twoCol);

            body.Children.Add(FieldLabel("分类"));
            StackPanel categories = new StackPanel();
            categories.Orientation = Orientation.Horizontal;
            AddCategory(categories, "assistant", "AI 助手");
            AddCategory(categories, "ide", "开发工具");
            AddCategory(categories, "other", "其他");
            body.Children.Add(categories);

            body.Children.Add(FieldLabel("图标"));
            Grid iconRow = new Grid();
            iconRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            iconRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            iconRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _iconPreview = new Border();
            _iconPreview.Width = 44;
            _iconPreview.Height = 44;
            _iconPreview.CornerRadius = new CornerRadius(11);
            _iconPreview.Background = new SolidColorBrush(p.SurfaceStrong);
            _iconPreview.BorderBrush = new SolidColorBrush(p.Divider);
            _iconPreview.BorderThickness = new Thickness(1);
            _iconPreview.Margin = new Thickness(0, 0, 12, 0);
            _iconPreview.Child = IconFallback("AI");
            iconRow.Children.Add(_iconPreview);
            StackPanel iconInfo = new StackPanel();
            iconInfo.VerticalAlignment = VerticalAlignment.Center;
            iconInfo.Children.Add(Ui.Text("自定义图标（可选）", 11.5, p.TextPrimary, FontWeights.Medium, Ui.FontUi));
            TextBlock iconHint = Ui.Text("留空时会自动从程序提取；支持 PNG / ICO / JPG。", 11.5, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            iconHint.Margin = new Thickness(0, 2, 0, 0);
            iconInfo.Children.Add(iconHint);
            Grid.SetColumn(iconInfo, 1);
            iconRow.Children.Add(iconInfo);
            StackPanel iconButtons = new StackPanel();
            iconButtons.Orientation = Orientation.Horizontal;
            ModernButton chooseIcon = new ModernButton(p, "选择…", false);
            chooseIcon.Height = 34;
            chooseIcon.Click += delegate { BrowseIcon(); };
            iconButtons.Children.Add(chooseIcon);
            Border clearIcon = TextLink("清除", p.TextTertiary, delegate
            {
                _iconPath = null;
                _iconPreview.Child = IconFallback("AI");
            });
            clearIcon.VerticalAlignment = VerticalAlignment.Center;
            clearIcon.Margin = new Thickness(6, 0, 0, 0);
            iconButtons.Children.Add(clearIcon);
            Grid.SetColumn(iconButtons, 2);
            iconRow.Children.Add(iconButtons);
            body.Children.Add(iconRow);

            _error = Ui.Text("", 12, p.Danger, FontWeights.Medium, Ui.FontUi);
            _error.Margin = new Thickness(1, 10, 0, 0);
            _error.TextWrapping = TextWrapping.Wrap;
            _error.Visibility = Visibility.Collapsed;
            body.Children.Add(_error);

            // Footer
            Grid footer = new Grid();
            footer.Margin = new Thickness(24, 14, 24, 18);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock footerHint = Ui.Text("添加后可以随时在列表中调整", 11.5, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            footerHint.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(footerHint);
            StackPanel footerButtons = new StackPanel();
            footerButtons.Orientation = Orientation.Horizontal;
            ModernButton cancel = new ModernButton(p, "取消", false);
            cancel.Height = 36;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += delegate { Close(); };
            footerButtons.Children.Add(cancel);
            ModernButton add = new ModernButton(p, "添加智能体", true);
            add.Height = 36;
            add.Click += delegate { Submit(); };
            footerButtons.Children.Add(add);
            Grid.SetColumn(footerButtons, 1);
            footer.Children.Add(footerButtons);
            Grid.SetRow(footer, 2);
            shell.Children.Add(footer);

            Content = card;
            _shakeTarget = card;

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
                else if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox)
                {
                    e.Handled = true;
                    Submit();
                }
            };
            Loaded += delegate { _name.Box.Focus(); };
            SetCategory("assistant");
        }

        private TextBlock FieldLabel(string text)
        {
            TextBlock t = Ui.Text(text, 11, _p.TextSecondary, FontWeights.SemiBold, Ui.FontUi);
            t.Margin = new Thickness(1, 13, 0, 6);
            return t;
        }

        private Border DialogButton(Palette p, string glyph, bool closeStyle, Action action)
        {
            Border b = new Border();
            b.Width = 32;
            b.Height = 27;
            b.CornerRadius = new CornerRadius(7);
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            b.Background = bg;
            b.Cursor = Cursors.Hand;
            TextBlock t = Ui.Text(glyph, 10, p.TextSecondary, FontWeights.Normal, Ui.FontIcon);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            SolidColorBrush fg = (SolidColorBrush)t.Foreground;
            b.MouseEnter += delegate
            {
                Ui.AnimateColor(bg, closeStyle ? Color.FromArgb(225, 226, 64, 57) : p.SurfaceHover, 110);
                Ui.AnimateColor(fg, closeStyle ? Colors.White : p.TextPrimary, 110);
            };
            b.MouseLeave += delegate
            {
                Ui.AnimateColor(bg, Colors.Transparent, 150);
                Ui.AnimateColor(fg, p.TextSecondary, 150);
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (action != null) action();
            };
            return b;
        }

        private Border TextLink(string text, Color color, Action click)
        {
            Border b = new Border();
            b.Padding = new Thickness(6, 4, 6, 4);
            b.CornerRadius = new CornerRadius(6);
            b.Cursor = Cursors.Hand;
            SolidColorBrush bg = new SolidColorBrush(Colors.Transparent);
            b.Background = bg;
            b.Child = Ui.Text(text, 12, color, FontWeights.Medium, Ui.FontUi);
            b.MouseEnter += delegate { Ui.AnimateColor(bg, _p.SurfaceHover, 100); };
            b.MouseLeave += delegate { Ui.AnimateColor(bg, Colors.Transparent, 150); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (click != null) click();
            };
            return b;
        }

        private FrameworkElement IconFallback(string text)
        {
            TextBlock t = Ui.Text(text, 15, _p.TextTertiary, FontWeights.SemiBold, Ui.FontDisplay);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        private void AddCategory(StackPanel host, string key, string label)
        {
            Border b = new Border();
            b.Height = 34;
            b.CornerRadius = new CornerRadius(8);
            b.BorderThickness = new Thickness(1);
            b.Padding = new Thickness(14, 0, 14, 0);
            b.Margin = new Thickness(0, 0, 8, 0);
            b.Cursor = Cursors.Hand;
            TextBlock t = Ui.Text(label, 12, _p.TextSecondary, FontWeights.Medium, Ui.FontUi);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                SetCategory(key);
            };
            _categoryButtons.Add(b);
            _categoryTexts.Add(t);
            host.Children.Add(b);
        }

        private void SetCategory(string key)
        {
            _category = key;
            for (int i = 0; i < _categoryButtons.Count; i++)
            {
                bool selected = (i == 0 && key == "assistant") || (i == 1 && key == "ide") || (i == 2 && key == "other");
                Border b = _categoryButtons[i];
                b.Background = new SolidColorBrush(selected ? _p.Accent : _p.Surface);
                b.BorderBrush = new SolidColorBrush(selected ? Ui.Alpha(_p.Accent, 40) : _p.Divider);
                _categoryTexts[i].Foreground = new SolidColorBrush(selected ? _p.TextOnAccent : _p.TextSecondary);
            }
        }

        private void BrowseTarget()
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "选择要添加的程序";
            dlg.Filter = "程序 (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|所有文件 (*.*)|*.*";
            dlg.CheckFileExists = true;
            if (dlg.ShowDialog(this) == true)
            {
                _target.Box.Text = dlg.FileName;
                if (string.IsNullOrEmpty(_name.Box.Text))
                    _name.Box.Text = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
            }
        }

        private void BrowseWorkDir()
        {
            try
            {
                using (WinForms.FolderBrowserDialog dlg = new WinForms.FolderBrowserDialog())
                {
                    dlg.Description = "选择工作目录";
                    dlg.ShowNewFolderButton = true;
                    if (dlg.ShowDialog() == WinForms.DialogResult.OK)
                        _workDir.Box.Text = dlg.SelectedPath;
                }
            }
            catch (Exception ex)
            {
                ShowError("无法打开文件夹选择器：" + ex.Message);
            }
        }

        private void BrowseIcon()
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "选择图标";
            dlg.Filter = "图片与图标 (*.png;*.ico;*.jpg;*.jpeg;*.bmp)|*.png;*.ico;*.jpg;*.jpeg;*.bmp|所有文件 (*.*)|*.*";
            dlg.CheckFileExists = true;
            if (dlg.ShowDialog(this) == true)
            {
                _iconPath = dlg.FileName;
                ImageSource src = Ui.LoadIcon(dlg.FileName, 96);
                if (src != null)
                {
                    Image img = new Image();
                    img.Source = src;
                    img.Stretch = Stretch.Uniform;
                    img.Width = 34;
                    img.Height = 34;
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    _iconPreview.Child = img;
                }
                else
                {
                    _iconPreview.Child = IconFallback("?");
                }
            }
        }

        private void Submit()
        {
            if (_busy) return;
            _error.Visibility = Visibility.Collapsed;
            if (string.IsNullOrEmpty(_name.Text))
            {
                ShowError("请填写显示名称。");
                _name.Box.Focus();
                return;
            }
            if (string.IsNullOrEmpty(_target.Text))
            {
                ShowError("请选择程序或填写启动目标。");
                _target.Box.Focus();
                return;
            }

            _busy = true;
            try
            {
                AgentConfig a = new AgentConfig();
                a.Name = _name.Text;
                a.Target = _target.Text;
                a.Arguments = _args.Text;
                a.WorkingDirectory = _workDir.Text;
                a.Category = _category;
                a.Source = AgentSources.Manual;
                a.Enabled = true;
                a.IconFile = _iconPath;

                string error;
                bool ok = _host.AddManualAgent(a, out error);
                if (!ok)
                {
                    _busy = false;
                    ShowError(string.IsNullOrEmpty(error) ? "添加失败。" : error);
                    return;
                }
                Result = a;
                DialogResult = true;
            }
            catch (Exception ex)
            {
                _busy = false;
                ShowError("添加失败：" + ex.Message);
            }
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visibility = Visibility.Visible;
            if (_shakeTarget != null)
            {
                TranslateTransform tt = _shakeTarget.RenderTransform as TranslateTransform;
                if (tt == null)
                {
                    tt = new TranslateTransform(0, 0);
                    _shakeTarget.RenderTransform = tt;
                }
                DoubleAnimationUsingKeyFrames anim = new DoubleAnimationUsingKeyFrames();
                anim.Duration = TimeSpan.FromMilliseconds(320);
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(0))));
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(-7, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60))));
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(-4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240))));
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320))));
                tt.BeginAnimation(TranslateTransform.XProperty, anim);
            }
        }
    }
}
