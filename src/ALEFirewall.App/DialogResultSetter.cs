using System;
using System.Windows;

namespace ALEFirewall.App
{
    /// <summary>
    /// Sets <see cref="Window.DialogResult"/> defensively. A dialog that is already
    /// closing (for example from a repeated automation click) throws
    /// <see cref="InvalidOperationException"/>; fall back to closing it.
    /// </summary>
    internal static class DialogResultSetter
    {
        public static void Set(Window dialog, bool result)
        {
            try
            {
                dialog.DialogResult = result;
            }
            catch (InvalidOperationException)
            {
                try
                {
                    dialog.Close();
                }
                catch
                {
                    // Already closed.
                }
            }
        }
    }
}
