using System;
using System.Windows;

namespace ALEFirewall.App
{
    /// <summary>
    /// Startup notice shown before the window connects to the elevated worker.
    /// Closing the dialog or choosing 退出 ends the application.
    /// </summary>
    public partial class WarningDialog : Window
    {
        public WarningDialog()
        {
            InitializeComponent();

            BodyText.Text = string.Join(Environment.NewLine + Environment.NewLine, new[]
            {
                "本工具会在 Windows 筛选平台（WFP）中按可执行文件身份添加持久化阻断规则。规则生效后，被阻断的程序将无法访问网络，包括出站、入站以及 IPv4、IPv6 连接。",
                "规则保存于系统筛选引擎中，重启后仍然生效。仅删除工具文件不会解除已有规则，如需清理请使用「清理全部规则」。",
                "正在运行的程序需重启后新规则才会生效。请仅对确认需要限制联网的程序添加规则。",
            });
        }

        public static WarningDialog Create() => new WarningDialog();

        private void OnConfirm(object sender, RoutedEventArgs e) => DialogResultSetter.Set(this, true);

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResultSetter.Set(this, false);
    }
}
