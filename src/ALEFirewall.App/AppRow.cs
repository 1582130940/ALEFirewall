using System.Windows;
using System.Windows.Media;
using ALEFirewall.Core.Broker;

namespace ALEFirewall.App
{
    /// <summary>Display model for one row in the blocked-application list.</summary>
    public sealed class AppRow
    {
        private static readonly Brush BlockedBackground = Freeze(Color.FromRgb(0xE0, 0xEB, 0xE1));
        private static readonly Brush BlockedForeground = Freeze(Color.FromRgb(0x2E, 0x7D, 0x32));
        private static readonly Brush PartialBackground = Freeze(Color.FromRgb(0xFB, 0xF0, 0xDC));
        private static readonly Brush PartialForeground = Freeze(Color.FromRgb(0xB2, 0x6A, 0x00));
        private static readonly Brush NormalPrimary = Freeze(Color.FromRgb(0x2E, 0x34, 0x40));
        private static readonly Brush NormalSecondary = Freeze(Color.FromRgb(0x6A, 0x70, 0x78));
        private static readonly Brush SystemPrimary = Freeze(Color.FromRgb(0x9A, 0xA2, 0xAB));
        private static readonly Brush SystemSecondary = Freeze(Color.FromRgb(0xAE, 0xB5, 0xBD));
        private static readonly Brush SystemPillBackground = Freeze(Color.FromRgb(0xEE, 0xF0, 0xF2));
        private static readonly Brush SystemPillForeground = Freeze(Color.FromRgb(0x8A, 0x91, 0x99));

        public AppRow(AppSnapshot app)
        {
            FileName = app.FileName;
            Path = app.Path;
            RuleName = app.RuleName;
            CoveredLayers = app.CoveredLayers;
            TotalLayers = app.TotalLayers;
            FileExists = app.FileExists;
            AllBlock = app.AllBlock;
            AllPersistent = app.AllPersistent;
            Source = app.Source;
            SourceDisplay = app.System ? app.Source + "（只读）" : app.Source;
            CanRename = app.CanRename;
            CanRemove = app.CanRemove;
            IsSystem = app.System;
            FilterCount = app.Filters;
            PersistentFilterCount = app.PersistentFilters;

            var named = !string.IsNullOrWhiteSpace(app.RuleName);
            DisplayName = named ? app.RuleName! : app.FileName;
            NameHintVisibility = named ? Visibility.Visible : Visibility.Collapsed;

            var total = app.TotalLayers > 0 ? app.TotalLayers : 4;
            CoverageText = app.CoveredLayers + "/" + total + " 层";
            PersistenceText = app.AllPersistent ? "是" : "否";

            var blocked = app.CoveredLayers >= total && app.AllBlock;
            StatusText = blocked ? "已阻断" : "部分覆盖";
            PrimaryForeground = app.System ? SystemPrimary : NormalPrimary;
            SecondaryForeground = app.System ? SystemSecondary : NormalSecondary;
            StatusBackground = app.System ? SystemPillBackground : blocked ? BlockedBackground : PartialBackground;
            StatusForeground = app.System ? SystemPillForeground : blocked ? BlockedForeground : PartialForeground;

            MissingVisibility = app.FileExists ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>True when <paramref name="app"/> maps to the same display row.</summary>
        public bool Matches(AppSnapshot app)
        {
            return string.Equals(Path, app.Path, System.StringComparison.Ordinal)
                   && string.Equals(RuleName, app.RuleName, System.StringComparison.Ordinal)
                   && string.Equals(FileName, app.FileName, System.StringComparison.Ordinal)
                   && FileExists == app.FileExists
                   && CoveredLayers == app.CoveredLayers
                   && TotalLayers == app.TotalLayers
                   && AllBlock == app.AllBlock
                   && AllPersistent == app.AllPersistent
                   && string.Equals(Source, app.Source, System.StringComparison.Ordinal)
                   && CanRename == app.CanRename
                   && CanRemove == app.CanRemove
                   && IsSystem == app.System
                   && FilterCount == app.Filters
                   && PersistentFilterCount == app.PersistentFilters;
        }

        public string FileName { get; }
        public string? RuleName { get; }
        public string DisplayName { get; }
        public string Path { get; }
        public int CoveredLayers { get; }
        public int TotalLayers { get; }
        public bool FileExists { get; }
        public bool AllBlock { get; }
        public bool AllPersistent { get; }
        public string Source { get; }
        public string SourceDisplay { get; }
        public bool CanRename { get; }
        public bool CanRemove { get; }
        public bool IsSystem { get; }
        public int FilterCount { get; }
        public int PersistentFilterCount { get; }
        public bool HasRuleName => !string.IsNullOrWhiteSpace(RuleName);
        public string StatusText { get; }
        public string CoverageText { get; }
        public string PersistenceText { get; }
        public string NameHint => FileName;
        public Visibility NameHintVisibility { get; }
        public Visibility MissingVisibility { get; }
        public Brush PrimaryForeground { get; }
        public Brush SecondaryForeground { get; }
        public Brush StatusBackground { get; }
        public Brush StatusForeground { get; }

        private static Brush Freeze(Color color)
        {
            // Frozen brushes are cheaper to render and safe to share across rows.
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
