using EXPC.IPBanManager.Infrastructure.Windows;
using Microsoft.Win32;
using System.IO;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    // Set only by the explicit readonly synthetic harness; production uses native Windows dialogs.
    private Func<bool, string?>? trustedFilePicker;

    private string? PickTrustedFile(bool import)
    {
        if (trustedFilePicker != null) return trustedFilePicker(import);
        if (smoke) return null;
        const string dialogId = "00a67d83-080f-4745-a512-5bd89268712d";
        if (import)
        {
            var dialog = new OpenFileDialog { Title = L.Get("TrustedLoad"), Filter = L.Get("TrustedTxtFilter"),
                DefaultExt = ".txt", CheckFileExists = true, Multiselect = false, ClientGuid = new(dialogId) };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }
        var save = new SaveFileDialog { Title = L.Get("TrustedSave"), Filter = L.Get("TrustedTxtFilter"),
            DefaultExt = ".txt", AddExtension = true, OverwritePrompt = true, ClientGuid = new(dialogId),
            FileName = $"EXPC-IPBan-Trusted-IP_{DateTime.Now:yyyy-MM-dd}.txt" };
        return save.ShowDialog(this) == true ? save.FileName : null;
    }

    private async Task ExchangeTrustedFileAsync(bool import)
    {
        string action = import ? "import-preset" : "export-preset";
        var request = new UiActionRequest(page, action, ActionTitle(action));
        if (!actions.TryBegin(request)) return;
        Interlocked.Increment(ref operationEpoch);
        executing = true; SaveDraft(); SetOperationInteraction(true); RenderPage();
        try
        {
            string? path = PickTrustedFile(import);
            if (path == null)
            {
                actions.Complete(UiActionPhase.Info, L.Get("TrustedFileCancelled"));
                manager.Log("INFO", L.Get("TrustedFileCancelled")); return;
            }
            if (smoke && !Path.GetFullPath(path).StartsWith(App.VerificationDirectory.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Readonly TXT test may only use synthetic verification files.");
            actions.Progress(L.Get(import ? "TrustedLoading" : "TrustedSaving")); UpdateActionViews();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            if (import)
            {
                var imported = await Task.Run(() => TrustedTextFile.Read(path));
                foreach (var invalid in imported.Invalid) manager.ApplicationLog.RejectedTrustedInput(invalid.Entry, invalid.Value);
                int added = await Task.Run(() => presetStore.Merge(imported.Addresses));
                LoadPreset(); targetIndex = 0;
                trustedApply.Imported(added > 0);
                int skipped = imported.Skipped + imported.Addresses.Length - added;
                string result = L.Format("MessageTemplateTrustedLoaded", added, skipped) + " " + L.Get("TrustedNotApplied");
                if (added == 0) result += " " + L.Get("TrustedNoChanges");
                if (imported.Invalid.Length > 0) result += " " + L.Get("TrustedInvalidInLog");
                actions.Complete(imported.Invalid.Length > 0 ? UiActionPhase.Warning : UiActionPhase.Success, result);
                manager.Log(imported.Invalid.Length > 0 ? "WARNING" : "PASS", result);
            }
            else
            {
                var addresses = presetStore.Load();
                await Task.Run(() => TrustedTextFile.Write(path, addresses));
                string result = L.Format("MessageTemplateTrustedSaved", addresses.Length);
                actions.Complete(UiActionPhase.Success, result); manager.Log("PASS", result);
            }
        }
        catch (Exception ex)
        {
            manager.ApplicationLog.Exception(action, ex);
            string message = L.Get(import ? "TrustedLoadFailed" : "TrustedSaveFailed") + " " + ex.GetType().Name;
            actions.Complete(UiActionPhase.Error, message); manager.Log("ERROR", message);
        }
        finally
        {
            // No probe, config write, service or firewall call belongs to file exchange.
            executing = false; SetOperationInteraction(false); RenderPage(); UpdateActionViews();
            // Render rebuilds the real Apply control after both the busy guard and preset state
            // have settled. Surface any safety gate inline; never silently leave it disabled.
        }
    }
}
