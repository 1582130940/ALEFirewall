using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ALEFirewall.Core;

namespace ALEFirewall.App
{
    /// <summary>
    /// Per-file rule name editor: a checkbox plus a name box per entry, so a
    /// discovered set can be trimmed before it is blocked.
    /// </summary>
    public partial class RuleNameDialog : Window
    {
        private readonly List<(string Path, CheckBox Box, TextBox Name)> _entries =
            new List<(string, CheckBox, TextBox)>();

        public RuleNameDialog()
        {
            InitializeComponent();
        }

        public static RuleNameDialog Create(string title, string hint, string confirmText)
        {
            var dialog = new RuleNameDialog();
            dialog.Title = title;
            dialog.HintText.Text = hint;
            dialog.ConfirmButton.Content = confirmText;
            return dialog;
        }

        public RuleNameDialog AddEntry(string path, string suggestedName)
        {
            var box = new CheckBox
            {
                Style = (System.Windows.Style)FindResource("Chk"),
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var name = new TextBlock
            {
                Text = Path.GetFileName(path),
                Foreground = (System.Windows.Media.Brush)FindResource("TextPrimary"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            var full = new TextBlock
            {
                Text = path,
                FontSize = 11,
                Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = path,
            };

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
            info.Children.Add(name);
            info.Children.Add(full);

            var nameBox = new TextBox
            {
                Style = (System.Windows.Style)FindResource("Tb"),
                Text = suggestedName,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0,
            };

            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });

            Grid.SetColumn(info, 1);
            Grid.SetColumn(nameBox, 2);
            row.Children.Add(box);
            row.Children.Add(info);
            row.Children.Add(nameBox);

            _entries.Add((path, box, nameBox));
            Rows.Children.Add(row);
            return this;
        }

        public RuleNameDialog Size(double width, double height)
        {
            Width = width;
            Height = height;
            return this;
        }

        /// <summary>Chosen targets; empty when the dialog was cancelled.</summary>
        public List<BlockTarget> Result { get; private set; } = new List<BlockTarget>();

        private void OnConfirmClick(object sender, RoutedEventArgs e)
        {
            Result = _entries
                .Where(x => x.Box.IsChecked == true)
                .Select(x => new BlockTarget(
                    x.Path,
                    string.IsNullOrWhiteSpace(x.Name.Text) ? null : x.Name.Text.Trim()))
                .ToList();

            DialogResultSetter.Set(this, true);
        }

        private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResultSetter.Set(this, false);
    }
}
