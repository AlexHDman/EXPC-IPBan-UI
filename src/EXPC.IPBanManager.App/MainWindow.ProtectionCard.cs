using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using Microsoft.Win32;
using System.IO;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private string CardUnavailableReason() => !startup.CanUseState ? L.Get("CardUnavailableState")
        : actions.IsBusy || executing ? L.Get("CardUnavailableBusy")
        : actions.Pending != null ? L.Get("CardUnavailableConfirmation") : "";

    private void UpdateCardAvailability()
    {
        string reason = CardUnavailableReason();
        HeaderCard.IsEnabled = reason.Length == 0;
        HeaderCard.ToolTip = reason.Length == 0 ? L.Get("ExportProtectionCard") : reason;
        System.Windows.Automation.AutomationProperties.SetHelpText(HeaderCard, reason);
    }

    private async void HeaderCard_Click(object sender, System.Windows.RoutedEventArgs e) => await ExportProtectionCardAsync();

    private async Task ExportProtectionCardAsync()
    {
        if (smoke) return; // Synthetic UI checks must never open a real save dialog.
        string reason = CardUnavailableReason();
        if (reason.Length != 0) { UpdateCardAvailability(); actions.Report(UiActionPhase.Info, L.Get("ExportProtectionCard"), reason, page); UpdateActionViews(); return; }
        var request = new UiActionRequest(page, "export-protection-card", L.Get("ExportProtectionCard"));
        if (!actions.TryBegin(request)) return;
        executing = true; SetOperationInteraction(true); UpdateActionViews();
        try
        {
            var data = ProtectionCardData.From(snapshot, Environment.MachineName, DateTimeOffset.Now);
            var dialog = new SaveFileDialog { Title = L.Get("ExportProtectionCard"), Filter = "PNG (*.png)|*.png", DefaultExt = ".png",
                AddExtension = true, OverwritePrompt = true, FileName = $"EXPC-IPBan_{data.Machine}_{data.At:yyyy-MM-dd}.png" };
            if (dialog.ShowDialog(this) != true) { actions.Complete(UiActionPhase.Info, L.Get("TrustedFileCancelled")); return; }
            string path = Path.GetFullPath(dialog.FileName);
            Paths.AssertOrdinaryDirectory(Path.GetDirectoryName(path)!);
            if (Paths.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Unsafe PNG destination.");
            byte[] bytes = ProtectionCardRenderer.Png(data);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { await File.WriteAllBytesAsync(temporary, bytes); File.Move(temporary, path, true); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            actions.Complete(UiActionPhase.Success, L.Get("CardSaved")); manager.Log("PASS", "Protection card exported; aggregate data only.");
        }
        catch (Exception ex) { manager.ApplicationLog.Exception("Protection card export", ex); actions.Complete(UiActionPhase.Error, L.Get("UI236")); }
        finally { executing = false; SetOperationInteraction(false); UpdateActionViews(); }
    }
}
