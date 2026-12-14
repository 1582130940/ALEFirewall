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
            CanRename = app.CanRename;

            var named = !string.IsNullOrWhiteSpace(app.RuleName);
            DisplayName = named ? app.RuleName! : app.FileName;
            NameHintVisibility = named ? Visibility.Visible : Visibility.Collapsed;

            var total = app.TotalLayers > 0 ? app.TotalLayers : 4;
            CoverageText = app.CoveredLayers + "/" + total + " 层";
            PersistenceText = app.AllPersistent ? "是" : "否";

            var blocked = app.CoveredLayers >= total && app.AllBlock;
            StatusText = blocked ? "已阻断" : "部分覆盖";
            StatusBackground = blocked ? BlockedBackground : PartialBackground;
            StatusForeground = blocked ? BlockedForeground : PartialForeground;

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
                   && CanRename == app.CanRename;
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
        public bool CanRename { get; }
        public string StatusText { get; }
        public string CoverageText { get; }
        public string PersistenceText { get; }
        public string NameHint => FileName;
        public Visibility NameHintVisibility { get; }
        public Visibility MissingVisibility { get; }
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
