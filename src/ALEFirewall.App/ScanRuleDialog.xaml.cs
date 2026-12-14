using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ALEFirewall.Core.Presets;

namespace ALEFirewall.App
{
    /// <summary>
    /// CRUD for the executable list the preset scan looks for.
    /// </summary>
    public partial class ScanRuleDialog : Window
    {
        private readonly List<(TextBox Exe, TextBox Name)> _entries = new List<(TextBox, TextBox)>();

        public ScanRuleDialog()
        {
            InitializeComponent();
        }

        public static ScanRuleDialog Create(ScanRuleStore store)
        {
            var dialog = new ScanRuleDialog { Store = store };

            foreach (var entry in store.Entries)
            {
                dialog.AddRow(entry.Executable, entry.RuleName);
            }

            return dialog;
        }

        /// <summary>The store to use after the dialog closes successfully.</summary>
        public ScanRuleStore Store { get; private set; } = ScanRuleStore.Load();

        private void AddRow(string exe, string name)
        {
            var exeBox = new TextBox
            {
                Style = (Style)FindResource("Tb"),
                Text = exe,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var nameBox = new TextBox
            {
                Style = (Style)FindResource("Tb"),
                Text = name,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var remove = new Button
            {
                Content = "删除",
                Style = (Style)FindResource("Btn"),
                MinWidth = 56,
                MinHeight = 24,
                Padding = new Thickness(8, 1, 8, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

            Grid.SetColumn(nameBox, 1);
            Grid.SetColumn(remove, 2);
            row.Children.Add(exeBox);
            row.Children.Add(nameBox);
            row.Children.Add(remove);

            var entry = (exeBox, nameBox);
            remove.Click += (_, _) =>
            {
                _entries.Remove(entry);
                Rows.Children.Remove(row);
            };

            _entries.Add(entry);
            Rows.Children.Add(row);
        }

        /// <summary>
        /// Stages the built-in list in the UI only; the file is written on Save, so
        /// cancelling after a reset leaves the stored list untouched.
        /// </summary>
        private void OnResetDefaults(object sender, RoutedEventArgs e)
        {
            _entries.Clear();
            Rows.Children.Clear();

            foreach (var entry in Presets.Adobe.Entries)
            {
                AddRow(entry.Executable, entry.RuleName);
            }
        }

        private void OnAddRow(object sender, RoutedEventArgs e) => AddRow(string.Empty, string.Empty);

        private void OnSave(object sender, RoutedEventArgs e)
        {
            var entries = _entries
                .Select(x => new PresetEntry(x.Exe.Text.Trim(), x.Name.Text.Trim()))
                .Where(x => x.Executable.Length > 0)
                .ToList();

            if (entries.Count == 0)
            {
                ShowError("无法保存", "扫描清单不能为空，请至少保留一项。");
                return;
            }

            try
            {
                Store.Save(entries);
                Store = ScanRuleStore.Load();
                DialogResultSetter.Set(this, true);
            }
            catch (Exception ex)
            {
                ShowError("保存失败", ex.Message);
            }
        }

        private void ShowError(string heading, string message)
        {
            var dialog = InfoDialog.Create(heading, null)
                .Size(460, 260)
                .AddSection("扫描规则", new[] { message });

            dialog.Owner = this;
            dialog.ShowDialog();
        }

        private void OnCancel(object sender, RoutedEventArgs e) => DialogResultSetter.Set(this, false);
    }
}
