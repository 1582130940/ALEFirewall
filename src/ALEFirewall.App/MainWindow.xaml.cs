using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ALEFirewall.Core;
using ALEFirewall.Core.Broker;
using ALEFirewall.Core.Presets;
using ALEFirewall.Core.Shell;
using Microsoft.Win32;

namespace ALEFirewall.App
{
    /// <summary>
    /// The window. Runs at the user's normal integrity level so Explorer
    /// drag-and-drop works; every WFP operation goes to the elevated worker that
    /// was started with a single UAC prompt (see <see cref="BrokerClient"/>).
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly ObservableCollection<AppRow> _rows = new ObservableCollection<AppRow>();
        private ScanRuleStore _scanRules = ScanRuleStore.Load();
        private BrokerClient? _client;
        private CancellationTokenSource? _scanCancellation;
        private bool _busy;
        private bool _suppressToggleEvents;
        private int _statusVersion;

        public MainWindow()
        {
            InitializeComponent();

            Title = AppVersion.Display;
            VersionText.Text = AppVersion.Current;
            AppList.ItemsSource = _rows;

            // Normal WPF/OLE drop works because the window is not elevated.
            AllowDrop = true;
            DragOver += OnDragOver;
            Drop += OnDrop;

            Loaded += OnWindowLoaded;
            Closed += (_, _) => _client?.Dispose();
        }

        // ------------------------------------------------------------------ load

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            // Show the notice before any UAC prompt or rule operation, every time.
            var warning = WarningDialog.Create();
            warning.Owner = this;
            if (warning.ShowDialog() != true)
            {
                Close();
                return;
            }

            // Status is read locally and does not depend on the worker; start it
            // immediately so the status bar still fills in if UAC is declined.
            _ = RefreshStatusAsync();
            await ConnectAsync();
        }

        /// <summary>
        /// Starts the elevated worker once per session. The window itself stays
        /// unprivileged, which is what keeps Explorer drag-and-drop working.
        /// </summary>
        private async Task ConnectAsync()
        {
            if (_busy)
            {
                return;
            }

            _busy = true;
            UpdateButtons();
            ShowNotice("正在请求管理员权限…", true);

            try
            {
                if (_client != null)
                {
                    _client.Dispose();
                    _client = null;
                }

                var client = await Task.Run(() => BrokerClient.StartAsync());
                if (client == null || !client.IsConnected)
                {
                    ShowNotice("需要管理员权限才能管理 Windows 筛选平台。请在用户账户控制提示中选择“是”，然后点击「刷新」重试。", false);
                    return;
                }

                _client = client;

                var response = await client.SendAsync(new BrokerRequest { Command = BrokerCommands.Hello });
                if (!response.Ok && response.Error != null)
                {
                    ShowNotice(response.Error, false);
                    return;
                }

                // Permission granted: drop the progress notice and show the state.
                NoticeBar.Visibility = Visibility.Collapsed;
                ApplyState(response);
            }
            catch (Exception ex)
            {
                ShowNotice(ex.Message, false);
            }
            finally
            {
                _busy = false;
                UpdateButtons();
            }
        }

        private async Task RefreshAllAsync()
        {
            if (_busy)
            {
                return;
            }

            if (_client == null || !_client.IsConnected)
            {
                await ConnectAsync();
            }
            else
            {
                await SendAsync(new BrokerRequest { Command = BrokerCommands.Hello }, "正在刷新…");
            }

            await RefreshStatusAsync();
        }

        /// <summary>Sends a request to the elevated worker and mirrors the reply.</summary>
        private async Task<BrokerResponse?> SendAsync(BrokerRequest request, string busyMessage)
        {
            if (_client == null || !_client.IsConnected)
            {
                ShowNotice("尚未连接后台管理进程，请点击「刷新」重新授权。", false);
                return null;
            }

            _busy = true;
            UpdateButtons();

            try
            {
                var response = await _client.SendAsync(request);

                // A transport failure carries no snapshot; keep the current list
                // instead of blanking it on a broken pipe.
                if (response.Ok || response.Apps.Length > 0 || response.Checks.Length > 0)
                {
                    ApplyState(response);
                }

                if (!response.Ok)
                {
                    ShowNotice(response.Error ?? "操作失败", false);
                }
                else if (response.Notices.Length > 0)
                {
                    ShowNotice(string.Join("；", response.Notices), true);
                }

                return response;
            }
            catch (Exception ex)
            {
                ShowNotice(ex.Message, false);
                return null;
            }
            finally
            {
                _busy = false;
                UpdateButtons();
            }
        }

        private void ApplyState(BrokerResponse response)
        {
            // Rebuilding the list must not silently drop the user's selection:
            // rename/refresh/status replies all pass through here.
            var selectedPaths = new HashSet<string>(
                AppList.SelectedItems.Cast<AppRow>().Select(r => r.Path),
                StringComparer.OrdinalIgnoreCase);

            // Reconcile in place when the shape is unchanged: replacing the whole
            // collection would recreate every row container and flicker on refresh.
            var apps = response.Apps;
            var sameShape = apps.Length == _rows.Count;
            if (sameShape)
            {
                for (var i = 0; i < apps.Length; i++)
                {
                    if (!string.Equals(_rows[i].Path, apps[i].Path, StringComparison.OrdinalIgnoreCase))
                    {
                        sameShape = false;
                        break;
                    }
                }
            }

            if (sameShape)
            {
                for (var i = 0; i < apps.Length; i++)
                {
                    if (!_rows[i].Matches(apps[i]))
                    {
                        _rows[i] = new AppRow(apps[i]);
                    }
                }
            }
            else
            {
                _rows.Clear();
                foreach (var app in apps)
                {
                    _rows.Add(new AppRow(app));
                }
            }

            if (selectedPaths.Count > 0)
            {
                var currentSelection = new HashSet<string>(
                    AppList.SelectedItems.Cast<AppRow>().Select(r => r.Path),
                    StringComparer.OrdinalIgnoreCase);

                if (!currentSelection.SetEquals(selectedPaths))
                {
                    foreach (var row in _rows.Where(r => selectedPaths.Contains(r.Path)))
                    {
                        AppList.SelectedItems.Add(row);
                    }
                }
            }

            var filters = response.Apps.Sum(a => a.Filters);
            var persistent = response.Apps.Sum(a => a.PersistentFilters);
            SummaryText.Text = _rows.Count == 0
                ? "当前没有已阻断的程序"
                : "共 " + _rows.Count + " 个程序被阻断 · " + filters + " 条过滤器"
                  + (persistent == filters ? "（全部持久化）" : "（持久化 " + persistent + " 条）");

            EmptyState.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateButtons();
        }

        /// <summary>
        /// Reads machine/network state off the UI thread and applies the latest
        /// result, so rapid refreshes cannot reorder stale replies.
        /// </summary>
        private async Task RefreshStatusAsync()
        {
            var version = ++_statusVersion;
            SystemStatus status;

            try
            {
                status = await Task.Run(() => SystemStatusReader.Read());
            }
            catch
            {
                return;
            }

            if (version != _statusVersion)
            {
                return;
            }

            ApplyStatus(status);
        }

        private void ApplyStatus(SystemStatus status)
        {
            MachineText.Text = status.MachineName;

            // One address only: index 0 is the default-route interface. The full
            // list goes in the tooltip so a multi-NIC machine cannot clip the bar.
            IpText.Text = status.IpText;
            IpText.ToolTip = status.Ipv4Addresses.Count <= 1
                ? status.IpText
                : "本机 IPv4：\n" + string.Join("\n", status.Ipv4Addresses);

            _suppressToggleEvents = true;
            try
            {
                FirewallToggle.IsChecked = status.FirewallEnabled;
                FirewallText.Text = status.FirewallEnabled ? "已开启" : "已关闭";

                ProxyToggle.IsChecked = status.ProxyEnabled;
                ProxyText.Text = status.ProxyText;
            }
            finally
            {
                _suppressToggleEvents = false;
            }
        }

        // --------------------------------------------------------------- actions

        private void OnAddClick(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择要阻断联网的程序",
                Filter = "程序文件 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*",
                Multiselect = true,
                CheckFileExists = true,
            };

            if (dialog.ShowDialog(this) == true)
            {
                AddPaths(dialog.FileNames, null);
            }
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;

            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                AddPaths(files, null);
            }
        }

        private void OnRemoveClick(object sender, RoutedEventArgs e) => RemoveRows(SelectedRows());

        private void OnRemoveContextClick(object sender, RoutedEventArgs e) => RemoveRows(SelectedRows());

        private async void OnRefreshClick(object sender, RoutedEventArgs e) =>
            await RefreshAllAsync();

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SelectAllRows();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None
                && !_busy && AppList.SelectedItems.Count > 0)
            {
                e.Handled = true;
                RemoveRows(SelectedRows());
            }
        }

        private void OnSelectAllClick(object sender, RoutedEventArgs e) => SelectAllRows();

        private void SelectAllRows()
        {
            if (AppList.Items.Count == 0)
            {
                return;
            }

            AppList.Focus();
            AppList.SelectAll();
            UpdateButtons();
        }

        private void OnListPreviewRightClick(object sender, MouseButtonEventArgs e)
        {
            if (!(e.OriginalSource is DependencyObject source)
                || !(ItemsControl.ContainerFromElement(AppList, source) is ListBoxItem item)
                || item.IsSelected)
            {
                return;
            }

            // Act on the row under the cursor, not on a selection made earlier.
            AppList.SelectedItems.Clear();
            item.IsSelected = true;
            item.Focus();
        }

        private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(e.OriginalSource is DependencyObject source)
                || !(ItemsControl.ContainerFromElement(AppList, source) is ListBoxItem))
            {
                return;
            }

            var row = SelectedRows().FirstOrDefault();
            if (row != null)
            {
                OpenContainingFolder(row.Path);
            }
        }

        private void UpdateButtons()
        {
            var selected = AppList.SelectedItems.Cast<AppRow>().ToList();
            var hasSelection = selected.Count > 0;
            var canRemove = selected.Any(r => r.CanRemove);
            var hasRules = _rows.Count > 0;

            AddButton.IsEnabled = !_busy;
            RefreshButton.IsEnabled = !_busy;
            RemoveButton.IsEnabled = !_busy && canRemove;
            ScanAdobeButton.IsEnabled = !_busy && _scanCancellation == null;
            ScanRulesButton.IsEnabled = !_busy && _scanCancellation == null;
            DiagnosticsButton.IsEnabled = !_busy;
            AboutButton.IsEnabled = !_busy;
            ChangelogButton.IsEnabled = !_busy;
            DonateButton.IsEnabled = !_busy;

            var single = selected.Count == 1 ? selected[0] : null;
            DetailsItem.IsEnabled = !_busy && hasSelection;
            RenameItem.IsEnabled = !_busy && single != null && single.CanRename;
            OpenLocationItem.IsEnabled = !_busy && hasSelection;
            CopyPathItem.IsEnabled = !_busy && hasSelection;
            SelectAllItem.IsEnabled = !_busy && hasRules;
            UnblockItem.IsEnabled = !_busy && canRemove;
            PurgeButton.IsEnabled = !_busy && hasRules;

            FirewallToggle.IsEnabled = !_busy;
            ProxyToggle.IsEnabled = !_busy;
        }

        private List<AppRow> SelectedRows() => AppList.SelectedItems.Cast<AppRow>().ToList();

        // ------------------------------------------------------------------- add

        private async void AddPaths(IEnumerable<string> items, AppPreset? preset)
        {
            if (_busy)
            {
                return;
            }

            var resolved = new List<string>();
            var skipped = 0;

            foreach (var item in items)
            {
                var exe = ShortcutResolver.ResolveExecutable(item);
                if (exe == null)
                {
                    skipped++;
                    continue;
                }

                if (!resolved.Any(p => string.Equals(p, exe, StringComparison.OrdinalIgnoreCase)))
                {
                    resolved.Add(exe);
                }
            }

            if (resolved.Count == 0)
            {
                ShowNotice("未找到可添加的程序。仅支持可执行文件（.exe），以及指向可执行文件的快捷方式（.lnk）。", false);
                return;
            }

            var editor = RuleNameDialog
                .Create(
                    resolved.Count == 1 ? "阻断程序" : "阻断 " + resolved.Count + " 个程序",
                    "规则名称用于区分列表中的条目，留空则仅显示程序名。",
                    "阻断")
                .Size(620, Math.Min(170 + resolved.Count * 46, 560));

            foreach (var path in resolved)
            {
                editor.AddEntry(path, preset?.RuleNameFor(path) ?? string.Empty);
            }

            editor.Owner = this;
            if (editor.ShowDialog() != true)
            {
                return;
            }

            var targets = editor.Result;
            if (targets.Count == 0)
            {
                return;
            }

            var response = await SendAsync(
                new BrokerRequest
                {
                    Command = BrokerCommands.Add,
                    Targets = targets.Select(t => new TargetDto { Path = t.Path, RuleName = t.RuleName }).ToArray(),
                },
                "正在应用规则…");

            if (response != null && response.Ok)
            {
                var suffix = skipped > 0 ? "，已跳过 " + skipped + " 个无效项" : string.Empty;
                ShowNotice("已阻断 " + targets.Count + " 个程序" + suffix
                           + "；正在运行的程序需重启后才会断开现有连接。", true);
            }
        }

        // ---------------------------------------------------------------- remove

        private async void RemoveRows(IReadOnlyList<AppRow> rows)
        {
            if (rows.Count == 0 || _busy)
            {
                return;
            }

            var removable = rows.Where(r => r.CanRemove).ToList();
            var skipped = rows.Count - removable.Count;
            if (removable.Count == 0)
            {
                ShowNotice("系统创建的规则仅作展示，无法解除。", false);
                return;
            }

            var message = removable.Count == 1
                ? "解除「" + removable[0].DisplayName + "」的阻断？\n\n" + removable[0].Path + "\n\n解除后它将恢复联网能力。"
                : "解除选中的 " + removable.Count + " 个规则？解除后它们将恢复联网能力。";

            if (skipped > 0)
            {
                message += "\n\n另有 " + skipped + " 条系统规则仅作展示，不会解除。";
            }

            if (!ConfirmDialog.Ask(this, "解除阻断", message, "解除"))
            {
                return;
            }

            var response = await SendAsync(
                new BrokerRequest
                {
                    Command = BrokerCommands.Remove,
                    Targets = removable.Select(r => new TargetDto { Path = r.Path }).ToArray(),
                },
                "正在解除阻断…");

            if (response != null && response.Ok)
            {
                ShowNotice("已解除阻断。", true);
            }
        }

        private async void OnRenameClick(object sender, RoutedEventArgs e)
        {
            var row = SelectedRows().FirstOrDefault();
            if (row == null)
            {
                return;
            }

            if (!row.CanRename)
            {
                ShowNotice(row.IsSystem
                    ? "系统创建的规则仅作展示，无法重命名或解除。"
                    : "该规则由其他程序创建，无法重命名，仅支持查看或解除。", false);
                return;
            }

            var editor = RuleNameDialog
                .Create("重命名规则", "留空则清除名称，仅显示程序名。", "保存")
                .Size(620, 170)
                .AddEntry(row.Path, row.RuleName ?? string.Empty);

            editor.Owner = this;
            if (editor.ShowDialog() != true)
            {
                return;
            }

            var target = editor.Result.FirstOrDefault();
            if (target == null)
            {
                return;
            }

            var response = await SendAsync(
                new BrokerRequest
                {
                    Command = BrokerCommands.Rename,
                    Targets = new[] { new TargetDto { Path = target.Path, RuleName = target.RuleName } },
                },
                "正在重命名…");

            if (response != null && response.Ok)
            {
                ShowNotice(string.IsNullOrWhiteSpace(target.RuleName)
                    ? "已清除规则名称。"
                    : "规则已重命名为「" + target.RuleName + "」。", true);
            }
        }

        private async void OnPurgeClick(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDialog.Ask(
                    this,
                    "清理全部规则",
                    "这将删除本工具添加的所有过滤器及自定义子层，使系统恢复到安装本工具之前的状态。\n\n确定要清理吗？",
                    "清理"))
            {
                return;
            }

            await SendAsync(new BrokerRequest { Command = BrokerCommands.Purge }, "正在清理规则…");
        }

        private void OnDetailsClick(object sender, RoutedEventArgs e)
        {
            var row = SelectedRows().FirstOrDefault();
            if (row != null)
            {
                InfoContent.ShowRuleDetails(this, row);
            }
        }

        private void OnOpenLocationClick(object sender, RoutedEventArgs e)
        {
            var row = SelectedRows().FirstOrDefault();
            if (row != null)
            {
                OpenContainingFolder(row.Path);
            }
        }

        private void OnCopyPathClick(object sender, RoutedEventArgs e)
        {
            var rows = SelectedRows();
            if (rows.Count == 0)
            {
                return;
            }

            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(r => r.Path)));
                ShowNotice("已复制 " + rows.Count + " 条路径到剪贴板。", true);
            }
            catch (Exception ex) when (ex is COMException || ex is ExternalException)
            {
                ShowNotice("复制失败：剪贴板正被其他程序占用。", false);
            }
        }

        // ------------------------------------------------------- firewall / proxy

        private async void OnFirewallToggled(object sender, RoutedEventArgs e)
        {
            if (_suppressToggleEvents || _busy)
            {
                return;
            }

            var enable = FirewallToggle.IsChecked == true;

            if (!enable && !ConfirmDialog.Ask(
                    this,
                    "关闭 Windows 防火墙",
                    "关闭后，所有程序（包括不受本工具管理的程序）都将失去 Windows 防火墙保护。\n\n确定要关闭吗？",
                    "关闭防火墙"))
            {
                _suppressToggleEvents = true;
                FirewallToggle.IsChecked = true;
                _suppressToggleEvents = false;
                return;
            }

            await SendAsync(
                new BrokerRequest { Command = BrokerCommands.SetFirewall, Enabled = enable },
                "正在切换防火墙…");

            // Re-read the real state even if the worker reported an error.
            await RefreshStatusAsync();
        }

        private async void OnProxyToggled(object sender, RoutedEventArgs e)
        {
            if (_suppressToggleEvents || _busy)
            {
                return;
            }

            var enable = ProxyToggle.IsChecked == true;
            _busy = true;
            UpdateButtons();

            try
            {
                // The proxy setting lives in HKCU and needs no elevation, so do it
                // here rather than in the worker (which may run as another admin
                // account after an over-the-shoulder UAC prompt).
                await Task.Run(() => SystemStatusReader.SetProxyEnabled(enable));
                ShowNotice(enable ? "已开启系统代理。" : "已关闭系统代理。", true);
            }
            catch (Exception ex)
            {
                ShowNotice("切换系统代理失败：" + ex.Message, false);
            }
            finally
            {
                _busy = false;
                UpdateButtons();
                await RefreshStatusAsync();
            }
        }

        // ----------------------------------------------------------- adobe scan

        private async void OnScanAdobeClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _scanCancellation != null)
            {
                return;
            }

            var preset = _scanRules.ToPreset();
            var found = await ScanPresetAsync(preset);

            if (found == null || found.Count == 0)
            {
                return;
            }

            // One click, one outcome: apply immediately with the preset's rule names.
            var response = await SendAsync(
                new BrokerRequest
                {
                    Command = BrokerCommands.Add,
                    Targets = found
                        .Select(p => new TargetDto { Path = p, RuleName = preset.RuleNameFor(p) })
                        .ToArray(),
                    SkipForeignExisting = true,
                },
                "正在应用规则…");

            if (response != null && response.Ok)
            {
                var skipped = response.Skipped;
                var applied = Math.Max(0, found.Count - skipped);
                var message = skipped > 0
                    ? "已阻断 " + applied + " 个程序；" + skipped + " 个程序已存在其他程序创建的阻断规则，未重复创建；正在运行的程序需重启后才会断开现有连接。"
                    : "已阻断 " + applied + " 个程序；正在运行的程序需重启后才会断开现有连接。";
                ShowNotice(message, true);
            }
        }

        private void OnStopScanClick(object sender, RoutedEventArgs e)
        {
            if (_scanCancellation != null)
            {
                _scanCancellation.Cancel();
                ScanTitle.Text = "正在停止扫描…";
            }
        }

        /// <summary>
        /// Scans with inline progress on the page rather than a modal dialog, so
        /// the Stop button stays reachable and nothing can be left on screen.
        /// </summary>
        private async Task<IReadOnlyList<string>?> ScanPresetAsync(AppPreset preset)
        {
            using (var cancellation = new CancellationTokenSource())
            {
                _scanCancellation = cancellation;

                var progress = new Progress<ScanProgress>(p =>
                {
                    ScanMessage.Text = "已扫描 " + p.DirectoriesScanned.ToString("N0") + " 个目录，找到 "
                                       + p.Found.Count + " 个\n" + p.Current;
                });

                ScanTitle.Text = "正在扫描 " + preset.Name;
                ScanMessage.Text = "正在检查已安装程序的位置…";
                ScanBar.Visibility = Visibility.Visible;
                UpdateButtons();

                PresetScanResult result;
                try
                {
                    result = await PresetScanner.ScanAsync(preset, progress, cancellation.Token);
                }
                catch (Exception ex)
                {
                    ScanBar.Visibility = Visibility.Collapsed;
                    ShowNotice("扫描失败：" + ex.Message, false);
                    return null;
                }
                finally
                {
                    _scanCancellation = null;
                    ScanBar.Visibility = Visibility.Collapsed;
                    UpdateButtons();
                }

                if (result.Found.Count == 0)
                {
                    var empty = InfoDialog
                        .Create("未找到匹配的程序", null)
                        .Size(520, 250)
                        .AddSection("扫描结果", new[]
                        {
                            "已扫描 " + result.DirectoriesScanned.ToString("N0") + " 个目录，未发现清单中的程序。",
                            "如果程序位于未连接的网络驱动器或已被卸载，可通过「添加程序」手动指定路径。",
                        });

                    empty.Owner = this;
                    empty.ShowDialog();
                    return null;
                }

                if (!result.Completed)
                {
                    ShowNotice("扫描已停止，将使用已找到的 " + result.Found.Count + " 个程序。", true);
                }

                return result.Found;
            }
        }

        private void OnScanRulesClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _scanCancellation != null)
            {
                return;
            }

            var dialog = ScanRuleDialog.Create(_scanRules);
            dialog.Owner = this;

            if (dialog.ShowDialog() == true)
            {
                _scanRules = dialog.Store;
                ShowNotice("扫描规则已保存（" + _scanRules.Entries.Count + " 项）。", true);
            }
        }

        // ------------------------------------------------------------- info views

        private async void OnDiagnosticsClick(object sender, RoutedEventArgs e)
        {
            var response = await SendAsync(
                new BrokerRequest { Command = BrokerCommands.SelfTest },
                "正在运行自检…");

            if (response != null && response.Checks.Length > 0)
            {
                InfoContent.ShowSelfTest(this, response.Checks);
            }
        }

        private void OnAboutClick(object sender, RoutedEventArgs e) => InfoContent.ShowAbout(this);

        private void OnChangelogClick(object sender, RoutedEventArgs e) => InfoContent.ShowChangelog(this);

        private void OnDonateClick(object sender, RoutedEventArgs e) => InfoContent.ShowDonate(this);

        // ------------------------------------------------------------------ misc

        private void ShowNotice(string message, bool success)
        {
            NoticeText.Text = message;
            NoticeBar.Background = (Brush)FindResource(success ? "OkBackground" : "ErrBackground");
            NoticeBar.BorderBrush = (Brush)FindResource(success ? "OkBackground" : "ErrBorder");
            NoticeText.Foreground = (Brush)FindResource(success ? "OkForeground" : "ErrForeground");
            NoticeBar.Visibility = Visibility.Visible;
        }

        private static void OpenContainingFolder(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
                    {
                        UseShellExecute = true,
                    });
                    return;
                }

                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
                }
            }
            catch
            {
                // Explorer unavailable; nothing useful to report.
            }
        }
    }
}
