using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ALEFirewall.App
{
    /// <summary>
    /// Shared read-only dialog used by 关于, 状态自检 and 更新日志.
    /// </summary>
    /// <remarks>
    /// A styled window instead of MessageBox: MessageBox renders the OS dialog
    /// (fixed font, no headings, no scroll for long text), which looked nothing
    /// like the rest of the application.
    /// </remarks>
    public partial class InfoDialog : Window
    {
        public InfoDialog()
        {
            InitializeComponent();
        }

        public static InfoDialog Create(string title, string? subtitle)
        {
            var dialog = new InfoDialog();
            dialog.Title = title;
            dialog.TitleText.Text = title;
            dialog.SubtitleText.Text = subtitle;
            dialog.SubtitleText.Visibility = string.IsNullOrWhiteSpace(subtitle)
                ? Visibility.Collapsed
                : Visibility.Visible;
            return dialog;
        }

        /// <summary>Section heading in the same style as the changelog headings.</summary>
        public InfoDialog AddHeading(string heading)
        {
            Body.Children.Add(new TextBlock
            {
                Text = heading,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimary"),
                Margin = new Thickness(0, Body.Children.Count == 0 ? 0 : 14, 0, 6),
            });

            return this;
        }

        /// <summary>Section heading followed by plain lines.</summary>
        public InfoDialog AddSection(string heading, IEnumerable<string> lines)
        {
            AddHeading(heading);

            foreach (var line in lines)
            {
                Body.Children.Add(new TextBlock
                {
                    Text = line,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 20,
                    Foreground = (Brush)FindResource("TextPrimary"),
                    Margin = new Thickness(0, 0, 0, 3),
                });
            }

            return this;
        }

        /// <summary>Section heading followed by bullet lines.</summary>
        public InfoDialog AddBullets(string heading, IEnumerable<string> bullets)
        {
            AddHeading(heading);

            foreach (var line in bullets)
            {
                Body.Children.Add(new TextBlock
                {
                    Text = "•  " + line,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 20,
                    Foreground = (Brush)FindResource("TextPrimary"),
                    Margin = new Thickness(2, 0, 0, 3),
                });
            }

            return this;
        }

        /// <summary>Appends arbitrary content (cards, links) to the body.</summary>
        public InfoDialog AddContent(UIElement content)
        {
            Body.Children.Add(content);
            return this;
        }

        /// <summary>Monospaced block, for diagnostics-style output.</summary>
        public InfoDialog AddMono(IEnumerable<string> lines)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };

            foreach (var line in lines)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = line,
                    FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("TextPrimary"),
                    Margin = new Thickness(0, 0, 0, 2),
                });
            }

            Body.Children.Add(panel);
            return this;
        }

        /// <summary>Replaces the generated body (used by the changelog renderer).</summary>
        public InfoDialog ReplaceBody(UIElement content)
        {
            Body.Children.Clear();
            Body.Children.Add(content);
            return this;
        }

        /// <summary>
        /// Sets the width. Height is derived from the content (SizeToContent) and
        /// clamped so a long changelog scrolls instead of filling the screen.
        /// </summary>
        public InfoDialog Size(double width, double maxHeight = 640)
        {
            Width = width;
            MaxHeight = maxHeight;

            if (BodyScroll != null)
            {
                BodyScroll.MaxHeight = maxHeight - 140;
            }

            return this;
        }

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
    }
}
