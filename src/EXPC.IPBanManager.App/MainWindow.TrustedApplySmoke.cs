using EXPC.IPBanManager.Core;
using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private async Task<object[]> VerifyTrustedApplyImportAsync()
    {
        if (!smoke || !renderingFixtures) throw new InvalidOperationException("Synthetic import fixture only.");
        var checks = new List<object>();
        string[] existing = ["192.0.2.10", "192.0.2.20", "198.51.100.30", "203.0.113.40"];
        string path = Path.Combine(App.VerificationDirectory, "trusted-apply-input.txt");
        try
        {
            foreach (string language in new[] { "ru", "en" })
            foreach (var test in new[] { ("changed", "192.0.2.50", true), ("identical", string.Join('\n', existing), false),
                ("duplicate-only", "192.0.2.10\n192.0.2.10", false), ("invalid-only", "invalid\n192.0.2.999", false),
                ("mixed", "192.0.2.50\ninvalid\n192.0.2.10", true), ("duplicate-new", "192.0.2.50\n192.0.2.50", true) })
            {
                preferences = new(language, true); ApplyPreferences();
                foreach (string address in presetStore.Load()) presetStore.Remove(address);
                presetStore.Merge(existing); LoadPreset(); trustedApply.Applied();
                snapshot = HealthyFixture() with { Whitelist = existing, Firewall = HealthyFixture().Firewall with { Whitelist = existing } };
                Navigate("whitelist"); RenderPage(); UpdateLayout();
                if (Descendants<Button>(PageHost).Single(x => x.Tag as string == "apply-preset").IsEnabled)
                    throw new InvalidOperationException("No-change Apply was enabled.");
                await File.WriteAllTextAsync(path, test.Item2);
                trustedFilePicker = _ => path;
                ClickAction("import-preset");
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (executing && watch.Elapsed < TimeSpan.FromSeconds(10))
                { await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(15); }
                if (executing) throw new TimeoutException("Synthetic import did not complete.");
                UpdateLayout();
                var apply = Descendants<Button>(PageHost).Single(x => x.Tag as string == "apply-preset");
                if (apply.IsEnabled != test.Item3 || trustedApply.IsDirty != test.Item3 || !snapshot.Whitelist.SequenceEqual(existing))
                    throw new InvalidOperationException("Immediate Apply re-evaluation failed: " + test.Item1 + "; reason=" + apply.ToolTip);
                if (!test.Item3 && !actions.Current.Message.Contains(L.Get("TrustedNoChanges"), StringComparison.Ordinal))
                    throw new InvalidOperationException("Missing no-change explanation.");
                checks.Add(new { Check = "Actual TXT import -> Apply IsEnabled without navigation/refresh", Language = language,
                    Case = test.Item1, ExpectedEnabled = test.Item3, ConfigUnchanged = true });
            }
        }
        finally { trustedFilePicker = null; }
        return checks.ToArray();
    }
}
