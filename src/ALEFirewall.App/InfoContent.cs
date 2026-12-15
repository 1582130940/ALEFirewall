using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ALEFirewall.Core;
using ALEFirewall.Core.Broker;

namespace ALEFirewall.App
{
    /// <summary>
    /// About / self-test / changelog content, kept out of MainWindow so that file
    /// stays focused on wiring the list and the toolbar.
    /// </summary>
    internal static class InfoContent
    {
        private const string ProjectUrl = "https://github.com/1582130940/ALEFirewall";

        public static void ShowAbout(Window owner)
        {
            var dialog = InfoDialog.Create("ALE Firewall", AppVersion.Current + "  ·  MIT License")
                .Size(560)
                .AddSection("作用", new[]
                {
                    "按可执行文件身份在 WFP 的 ALE（应用层强制）授权层添加持久化阻断规则，阻断在路由与 VPN 分流之前生效。",
                })
                .AddBullets("功能", new[]
                {
                    "覆盖出站、入站与 IPv4、IPv6 四条 ALE 授权层",
                    "规则保存于系统筛选引擎，重启后继续生效",
                    "支持拖入可执行文件与快捷方式，规则名称可自定义",
                    "支持按可编辑清单扫描本机磁盘并批量阻断",
                    "状态栏显示设备名称、主 IPv4 地址、防火墙与系统代理状态",
                    "读取 WFP ALE 层的全部阻断规则并标注来源，系统规则只读展示",
                    "提供状态自检，辅助排查环境问题",
                })
                .AddHeading("作者")
                .AddContent(BuildPersonCard(
                    LoadImage("ALEFirewall.AuthorAvatar.jpg"),
                    "Albert Xu",
                    null,
                    "Copyright © 2026 Albert Xu. All rights reserved.",
                    ProjectUrl,
                    clickable: true))
                .AddHeading("AppBlock 作者")
                .AddContent(BuildPersonCard(
                    LoadImage("ALEFirewall.AppBlockAvatar.jpg"),
                    "Xianyu Fu",
                    "野塘",
                    null,
                    null,
                    clickable: false));

            dialog.Owner = owner;
            dialog.ShowDialog();
        }

        /// <summary>
        /// Shows a self-test report produced by the elevated worker (the window
        /// itself cannot open the WFP engine).
        /// </summary>
        public static void ShowSelfTest(Window owner, IReadOnlyList<CheckSnapshot> checks)
        {
            var failed = checks.Count(c => !c.Passed);

            var dialog = InfoDialog.Create(
                "状态自检",
                failed == 0 ? "全部检查通过" : "发现 " + failed + " 处异常");

            var lines = checks
                .Select(c => (c.Passed ? "  OK   " : "  !!   ") + c.Name + "：" + c.Detail)
                .ToList();

            dialog.Size(620).AddMono(lines);
            dialog.Owner = owner;
            dialog.ShowDialog();
        }

        public static void ShowRuleDetails(Window owner, AppRow row)
        {
            var dialog = InfoDialog.Create("规则详情", row.DisplayName)
                .Size(620, 560)
                .AddSection("基本信息", new[]
                {
                    "规则名称：" + (row.HasRuleName ? row.RuleName : "（未设置）"),
                    "程序：" + row.FileName,
                    "完整路径：" + row.Path,
                    "状态：" + row.StatusText,
                    "覆盖层数：" + row.CoverageText,
                    "持久化：" + row.PersistenceText,
                    "过滤器数量：" + row.FilterCount + " 条（持久化 " + row.PersistentFilterCount + " 条）",
                    "来源：" + row.Source,
                    "可重命名：" + (row.CanRename ? "是" : "否") + "；可解除：" + (row.CanRemove ? "是" : "否"),
                });

            if (row.IsSystem)
            {
                dialog.AddSection("只读规则", new[]
                {
                    "该规则由 Windows 系统或非持久化会话创建，仅作展示，",
                    "本工具不会修改或解除它；系统会在需要时自动维护。",
                });
            }

            dialog.Owner = owner;
            dialog.ShowDialog();
        }

        public static void ShowDonate(Window owner)
        {
            var dialog = InfoDialog.Create("赞赏作者", "请作者喝杯咖啡").Size(420, 620);
            var qr = LoadImage("ALEFirewall.RewardQr.jpg");

            if (qr != null)
            {
                dialog.AddContent(new Image
                {
                    Source = qr,
                    Width = 320,
                    Height = 320,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 2),
                });
            }

            dialog.Owner = owner;
            dialog.ShowDialog();
        }

        public static void ShowChangelog(Window owner)
        {
            var text = EmbeddedText.Read("ALEFirewall.Changelog.md") ?? "（未找到更新日志）";
            var dialog = InfoDialog.Create("更新日志", null).Size(560, 620);

            var body = new StackPanel();
            var primary = (Brush)Application.Current.Resources["TextPrimary"];

            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.TrimEnd();

                if (line.Length == 0)
                {
                    body.Children.Add(new Border { Height = 6 });
                    continue;
                }

                if (line.StartsWith("### "))
                {
                    body.Children.Add(Heading(line.Substring(4), 12, 14, 4));
                    continue;
                }

                if (line.StartsWith("## "))
                {
                    body.Children.Add(Heading(line.Substring(3), 15, 4, 8));
                    continue;
                }

                if (line.StartsWith("# "))
                {
                    body.Children.Add(Heading(line.Substring(2), 18, 0, 8));
                    continue;
                }

                var isBullet = line.StartsWith("- ");
                body.Children.Add(new TextBlock
                {
                    Text = (isBullet ? "•  " : string.Empty) + StripMarkdown(isBullet ? line.Substring(2) : line),
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 20,
                    Margin = isBullet ? new Thickness(2, 0, 0, 3) : new Thickness(0),
                    Foreground = primary,
                });
            }

            dialog.ReplaceBody(body);
            dialog.Owner = owner;
            dialog.ShowDialog();
        }

        // ------------------------------------------------------------- about

        /// <summary>
        /// Person card used on the About dialog: round avatar, name, optional
        /// subtitle/note. Clickable cards open <paramref name="url"/>.
        /// </summary>
        private static UIElement BuildPersonCard(
            ImageSource? avatar,
            string name,
            string? subtitle,
            string? note,
            string? url,
            bool clickable)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var avatarShape = new Ellipse
            {
                Width = 42,
                Height = 42,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = avatar != null
                    ? new ImageBrush(avatar) { Stretch = Stretch.UniformToFill }
                    : (Brush)Application.Current.Resources["SurfacePressed"],
            };
            grid.Children.Add(avatarShape);

            var text = new StackPanel
            {
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            text.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["TextPrimary"],
            });

            if (!string.IsNullOrEmpty(subtitle))
            {
                var accent = clickable ? "AccentBrush" : "TextSecondary";
                text.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11,
                    Margin = new Thickness(0, 2, 0, 0),
                    Foreground = (Brush)Application.Current.Resources[accent],
                });
            }


            if (!string.IsNullOrEmpty(note))
            {
                text.Children.Add(new TextBlock
                {
                    Text = note,
                    FontSize = 11,
                    Margin = new Thickness(0, 2, 0, 0),
                    Foreground = (Brush)Application.Current.Resources["TextSecondary"],
                });
            }

            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            if (!clickable || url == null)
            {
                return new Border
                {
                    Style = (Style)Application.Current.Resources["Card"],
                    Child = grid,
                };
            }

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var arrow = new TextBlock
            {
                Text = "›",
                FontSize = 18,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.Resources["TextSecondary"],
            };
            Grid.SetColumn(arrow, 2);
            grid.Children.Add(arrow);

            var button = new Button
            {
                Style = (Style)Application.Current.Resources["CardButton"],
                Content = grid,
                ToolTip = "打开 GitHub 项目主页",
            };
            AutomationProperties.SetAutomationId(button, "AuthorLink");
            button.Click += (_, _) => OpenUrl(url);
            return button;
        }

        private static ImageSource? LoadImage(string resourceName)
        {
            try
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        return null;
                    }

                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }
            }
            catch
            {
                return null;
            }
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // No default browser available; nothing else to do.
            }
        }

        // -------------------------------------------------------- changelog

        private static TextBlock Heading(string text, double size, double top, double bottom)
        {
            return new TextBlock
            {
                Text = StripMarkdown(text),
                FontSize = size,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, top, 0, bottom),
                Foreground = (Brush)Application.Current.Resources["TextPrimary"],
            };
        }

        /// <summary>Drops light markdown decoration so the dialog shows clean prose.</summary>
        private static string StripMarkdown(string text)
        {
            var result = text.Replace("**", string.Empty).Replace("`", string.Empty);

            var open = result.IndexOf('[');
            if (open >= 0)
            {
                var close = result.IndexOf(']', open);
                if (close > open && close + 1 < result.Length && result[close + 1] == '(')
                {
                    var urlEnd = result.IndexOf(')', close + 1);
                    if (urlEnd > close)
                    {
                        result = result.Substring(0, open)
                                 + result.Substring(open + 1, close - open - 1)
                                 + result.Substring(urlEnd + 1);
                    }
                }
            }

            return result.Trim();
        }
    }
}
