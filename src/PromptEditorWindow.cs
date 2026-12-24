using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CopilotRadial
{
    /// <summary>
    /// Small editor for a personal prompt. Editing a community prompt creates a
    /// local copy instead of touching the synced record, so a later sync can
    /// never overwrite the user's changes.
    /// </summary>
    internal sealed class PromptEditorDialog : Window
    {
        private readonly Palette _p;
        private readonly PromptLibrary _library;
        private readonly PromptItem _existing;
        private readonly bool _isCopy;
        private readonly TextField _title;
        private readonly TextField _trigger;
        private readonly TextField _category;
        private readonly TextField _tags;
        private readonly TextBox _body;
        private readonly TextBlock _error;

        public PromptItem Result;

        private PromptEditorDialog(Palette p, PromptLibrary library, PromptItem existing)
        {
            _p = AppSkin.Console(p);
            _library = library;
            _existing = existing;
            _isCopy = existing != null && !existing.IsLocal;

            bool editing = existing != null;
            Title = _isCopy ? "复制为我的提示词" : (editing ? "编辑提示词" : "新建提示词");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = 580;
            Height = 658;
            FontFamily = Ui.FontUi;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            Border card = new Border();
            card.Margin = new Thickness(24);
            card.CornerRadius = new CornerRadius(18);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(p.IsDark
                ? Color.FromArgb(42, 255, 255, 255)
                : Color.FromArgb(200, 255, 255, 255));
            card.Background = new SolidColorBrush(p.IsDark
                ? Color.FromArgb(252, 27, 29, 35)
                : Color.FromArgb(252, 252, 253, 255));
            Ui.SetShadow(card, Colors.Black, 34, 8, p.IsDark ? 0.50 : 0.22);
            card.Padding = new Thickness(24, 21, 24, 18);

            Grid content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            StackPanel heading = new StackPanel();
            TextBlock h = Ui.Text(Title, 17, p.TextPrimary, FontWeights.SemiBold, Ui.FontDisplay);
            heading.Children.Add(h);
            TextBlock sub = Ui.Text(_isCopy
                    ? "社区词条会保持只读；保存后生成一条属于你的提示词。"
                    : "标题用于搜索，短码可用 :短码 快速定位。",
                12.5, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            sub.TextWrapping = TextWrapping.Wrap;
            sub.Margin = new Thickness(0, 5, 0, 0);
            heading.Children.Add(sub);
            content.Children.Add(heading);

            ScrollViewer formScroll = new ScrollViewer();
            formScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            formScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            formScroll.Margin = new Thickness(0, 16, 0, 0);
            Grid.SetRow(formScroll, 1);

            StackPanel form = new StackPanel();

            form.Children.Add(FieldLabel("标题"));
            _title = new TextField(p, "例如：代码审查助手", existing == null ? "" : existing.Title, false);
            form.Children.Add(_title.Root);

            Grid metaRow = new Grid();
            metaRow.Margin = new Thickness(0, 12, 0, 0);
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            StackPanel cat = new StackPanel();
            cat.Children.Add(FieldLabel("分类"));
            _category = new TextField(p, "通用", existing == null ? "通用" : existing.Category, false);
            cat.Children.Add(_category.Root);
            metaRow.Children.Add(cat);
            StackPanel trig = new StackPanel();
            trig.Children.Add(FieldLabel("短码（可选）"));
            _trigger = new TextField(p, "review", existing == null ? "" : existing.Trigger, false);
            trig.Children.Add(_trigger.Root);
            Grid.SetColumn(trig, 2);
            metaRow.Children.Add(trig);
            form.Children.Add(metaRow);

            form.Children.Add(FieldLabel("标签（用逗号分隔）"));
            _tags = new TextField(p, "写作, 代码, 常用", existing == null ? "" : JoinTags(existing.Tags), false);
            form.Children.Add(_tags.Root);

            form.Children.Add(FieldLabel("提示词内容"));
            _body = new TextBox();
            _body.AcceptsReturn = true;
            _body.TextWrapping = TextWrapping.Wrap;
            _body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _body.Background = Brushes.Transparent;
            _body.BorderThickness = new Thickness(0);
            _body.Foreground = new SolidColorBrush(p.TextPrimary);
            _body.CaretBrush = new SolidColorBrush(p.Accent);
            _body.SelectionBrush = new SolidColorBrush(Ui.Alpha(p.Accent, 90));
            _body.FontSize = 13;
            _body.FontFamily = Ui.FontUi;
            _body.Padding = new Thickness(1, 1, 5, 1);
            _body.Text = existing == null ? "" : existing.Body;
            _body.VerticalContentAlignment = VerticalAlignment.Top;
            _body.Height = 196;
            Border bodyBox = new Border();
            bodyBox.CornerRadius = new CornerRadius(10);
            bodyBox.BorderThickness = new Thickness(1);
            SolidColorBrush bodyBorder = new SolidColorBrush(p.Divider);
            SolidColorBrush bodyBg = new SolidColorBrush(Color.FromArgb(p.IsDark ? (byte)40 : (byte)24,
                p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
            bodyBox.BorderBrush = bodyBorder;
            bodyBox.Background = bodyBg;
            bodyBox.Padding = new Thickness(12, 9, 12, 9);
            Grid bodyHost = new Grid();
            bodyHost.Children.Add(_body);
            TextBlock bodyPlaceholder = Ui.Text("在这里粘贴或编写提示词…", 12.5, p.TextTertiary,
                FontWeights.Normal, Ui.FontUi);
            bodyPlaceholder.Margin = new Thickness(2, 3, 0, 0);
            bodyPlaceholder.VerticalAlignment = VerticalAlignment.Top;
            bodyPlaceholder.IsHitTestVisible = false;
            bodyPlaceholder.Visibility = string.IsNullOrEmpty(_body.Text) ? Visibility.Visible : Visibility.Collapsed;
            _body.TextChanged += delegate
            {
                bodyPlaceholder.Visibility = string.IsNullOrEmpty(_body.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            bodyHost.Children.Add(bodyPlaceholder);
            bodyBox.Child = bodyHost;
            bodyBox.MouseLeftButtonDown += delegate { _body.Focus(); };
            _body.GotFocus += delegate
            {
                Ui.AnimateColor(bodyBorder, Ui.Alpha(p.Accent, p.IsDark ? (byte)165 : (byte)205), 140);
                Ui.AnimateColor(bodyBg, Color.FromArgb(p.IsDark ? (byte)52 : (byte)16,
                    p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B), 140);
            };
            _body.LostFocus += delegate
            {
                Ui.AnimateColor(bodyBorder, p.Divider, 180);
                Ui.AnimateColor(bodyBg, Color.FromArgb(p.IsDark ? (byte)40 : (byte)24,
                    p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B), 180);
            };
            form.Children.Add(bodyBox);

            _error = Ui.Text("", 12, p.Danger, FontWeights.Medium, Ui.FontUi);
            _error.Margin = new Thickness(1, 8, 0, 0);
            _error.TextWrapping = TextWrapping.Wrap;
            form.Children.Add(_error);

            formScroll.Content = form;
            content.Children.Add(formScroll);

            Grid buttons = new Grid();
            buttons.Margin = new Thickness(0, 16, 0, 0);
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock hint = Ui.Text("Ctrl + Enter 保存 · Esc 取消", 11.5, p.TextSecondary, FontWeights.Normal, Ui.FontUi);
            hint.VerticalAlignment = VerticalAlignment.Center;
            buttons.Children.Add(hint);
            ModernButton cancel = new ModernButton(p, "取消", false);
            cancel.Height = 36;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.Click += delegate { Close(); };
            Grid.SetColumn(cancel, 1);
            buttons.Children.Add(cancel);
            ModernButton save = new ModernButton(p, _isCopy ? "复制并保存" : (editing ? "保存修改" : "创建提示词"), true);
            save.Height = 36;
            save.Click += delegate { Save(); };
            Grid.SetColumn(save, 2);
            buttons.Children.Add(save);
            content.Children.Add(buttons);
            Grid.SetRow(buttons, 2);

            card.Child = content;
            Content = card;

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Close();
                }
                else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    e.Handled = true;
                    Save();
                }
            };
            Loaded += delegate
            {
                _title.Box.Focus();
                _title.Box.SelectAll();
            };
        }

        private TextBlock FieldLabel(string text)
        {
            TextBlock t = Ui.Text(text, 12, _p.TextSecondary, FontWeights.SemiBold, Ui.FontUi);
            t.Margin = new Thickness(1, 10, 0, 6);
            return t;
        }

        private static string JoinTags(List<string> tags)
        {
            if (tags == null || tags.Count == 0) return "";
            return string.Join(", ", tags.ToArray());
        }

        private static List<string> ParseTags(string text)
        {
            List<string> tags = new List<string>();
            if (string.IsNullOrEmpty(text)) return tags;
            string[] parts = text.Split(new char[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string tag = parts[i].Trim();
                if (tag.Length == 0) continue;
                bool duplicate = false;
                for (int j = 0; j < tags.Count; j++)
                    if (string.Equals(tags[j], tag, StringComparison.OrdinalIgnoreCase)) { duplicate = true; break; }
                if (!duplicate) tags.Add(tag);
            }
            return tags;
        }

        private void Save()
        {
            string title = _title.Text;
            string body = _body.Text == null ? "" : _body.Text.Trim();
            if (title.Length == 0)
            {
                _error.Text = "请填写标题。";
                _title.Box.Focus();
                return;
            }
            if (body.Length == 0)
            {
                _error.Text = "请填写提示词内容。";
                _body.Focus();
                return;
            }

            try
            {
                if (_existing != null && _existing.IsLocal && !_isCopy)
                {
                    _library.UpdateLocal(_existing, title, body, _category.Text, ParseTags(_tags.Text), _trigger.Text);
                    Result = _existing;
                }
                else
                {
                    Result = _library.AddLocal(title, body, _category.Text, ParseTags(_tags.Text), _trigger.Text);
                }
                DialogResult = true;
            }
            catch (Exception ex)
            {
                Log.Error("保存提示词失败", ex);
                _error.Text = "保存失败：" + ex.Message;
            }
        }

        public static bool Show(Window owner, Palette p, PromptLibrary library, PromptItem existing)
        {
            PromptItem ignored;
            return ShowResult(owner, p, library, existing, out ignored);
        }

        public static bool ShowResult(Window owner, Palette p, PromptLibrary library, PromptItem existing,
            out PromptItem result)
        {
            PromptEditorDialog d = new PromptEditorDialog(p, library, existing);
            if (owner != null && owner.IsVisible) d.Owner = owner;
            else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            bool? ok = d.ShowDialog();
            result = ok == true ? d.Result : null;
            return ok == true;
        }
    }
}
