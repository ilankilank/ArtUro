using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;

namespace AtelierIndexDesktop.Dialogs;

public partial class DiagnosticsDialog : Window
{
    public sealed record DiagnosticViewModel(
        string Source,
        string Status,
        string Details,
        string Error,
        bool HasError,
        IBrush StatusBackground,
        IBrush StatusForeground);

    public DiagnosticsDialog()
    {
        InitializeComponent();

        var report = DiagnosticsStore.Snapshot();
        ReportSubheaderText.Text = string.IsNullOrWhiteSpace(report.Artist)
            ? "Nessuna ricerca recente registrata."
            : $"Ricerca per \"{report.Artist}\" · Iniziata alle {report.StartedAtUtc.ToLocalTime():HH:mm:ss}";

        var vms = report.Sources.Select(s =>
        {
            var isOk = s.Status == "Completata";
            var bg = isOk ? AvaloniaThemeManager.Brush("SageBrush") : new SolidColorBrush(Color.Parse("#FDE8E4"));
            var fg = isOk ? AvaloniaThemeManager.Brush("InkBrush") : new SolidColorBrush(Color.Parse("#D9381E"));
            var details = $"{s.Accepted} accettate di {s.Candidates} candidate · {s.DurationMilliseconds} ms";
            if (s.FromCache) details += " (da cache)";

            return new DiagnosticViewModel(
                s.Source,
                s.Status,
                details,
                s.Error,
                !string.IsNullOrWhiteSpace(s.Error),
                bg,
                fg);
        }).ToList();

        DiagnosticsItemsControl.ItemsSource = vms;
        ExportJsonButton.Click += (_, _) => Export();
    }

    private void Export()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"ArtUro-diagnostica-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        DiagnosticsStore.Export(tempFile);
        try
        {
            Process.Start(new ProcessStartInfo { FileName = tempFile, UseShellExecute = true });
        }
        catch { }
    }
}
