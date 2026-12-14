using System.Windows;

namespace ALEFirewall.App
{
    /// <summary>
    /// Themed replacement for <see cref="MessageBox"/> confirmation prompts.
    /// </summary>
    /// <remarks>
    /// MessageBox renders the OS dialog, which uses a different font, spacing and
    /// button style from the rest of the application; every confirmation in this
    /// app goes through here instead so the UI stays consistent.
    /// </remarks>
    public partial class ConfirmDialog : Window
    {
        public ConfirmDialog()
        {
            InitializeComponent();
        }

        /// <summary>Shows the prompt and returns true when the primary action was chosen.</summary>
        public static bool Ask(Window owner, string heading, string body, string confirmText)
        {
            var dialog = new ConfirmDialog
            {
                Owner = owner,
                Title = heading,
            };

            dialog.HeadingText.Text = heading;
            dialog.BodyText.Text = body;
            dialog.ConfirmButton.Content = confirmText;

            return dialog.ShowDialog() == true;
        }

        private void OnConfirm(object sender, RoutedEventArgs e) => DialogResultSetter.Set(this, true);

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResultSetter.Set(this, false);
    }
}
