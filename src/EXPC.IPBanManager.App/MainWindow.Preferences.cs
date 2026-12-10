using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private UserPreferences preferences = UserPreferences.Default;
    private string PreferencesPath => smoke ? Path.Combine(App.VerificationDirectory, "preferences.local.json") : UserPreferences.DefaultPath;
    private void InitializePreferences()
    {
        try { preferences = smoke ? new("ru") : UserPreferences.LoadMigrating(PreferencesPath, UserPreferences.LegacyPath); }
        catch (Exception ex) { manager.ApplicationLog.Exception("Load preferences", ex); }
        ApplyPreferences();
    }
    private void ApplyPreferences()
    {
        L.SetLanguage(preferences.Language);
        ActionStatusView.ReducedMotion = preferences.ReducedMotion;
        foreach (var key in L.Keys) Application.Current.Resources["loc." + key] = L.Get(key);
        string[] headers = ["Time", "Level", "Message"];
        for (int i = 0; i < OperationLog.Columns.Count; i++) OperationLog.Columns[i].Header = L.Get(headers[i]);
    }
    private void UpdateFooter()
    {
        var tone = actions.Current.Phase;
        Footer.Text = actions.IsBusy ? L.Get("UI133") : tone == UiActionPhase.Error ? L.Get("UI134") :
            tone == UiActionPhase.Warning || snapshot.Overall == "ATTENTION" ? L.Get("UI135") : L.Get("UI136");
        Footer.Foreground = Brush(actions.IsBusy ? "#4BCBDD" : tone == UiActionPhase.Error ? "#D77780" :
            tone == UiActionPhase.Warning || snapshot.Overall == "ATTENTION" ? "#EABA60" : "#92ADB7");
    }
    private void SavePreferences(UserPreferences value)
    {
        try
        {
            value.Save(PreferencesPath); preferences = value; ApplyPreferences();
            SaveDraft(); DecorateNavigation(); UpdateHeader(); RenderPage();
            fullLogWindow?.RefreshLanguage();
        }
        catch (Exception ex) { ReportException(L.Get("UI137"), ex); }
    }
    private void OpenDataFolder()
    {
        try
        {
            string directory = Path.GetDirectoryName(PreferencesPath)!;
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                { Arguments = "\"" + directory + "\"", UseShellExecute = true });
            Report(UiActionPhase.Success, L.Get("UI138"), L.Get("UI139"));
        }
        catch (Exception ex) { ReportException(L.Get("UI138"), ex); }
    }
    private void RenderPreferences(StackPanel body)
    {
        var options = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; var about = new StackPanel();
        body.Children.Add(options); body.Children.Add(about);
        var language = new ComboBox { Width = 250, MinHeight = 42, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Left,
            Name = "LanguageChoice",
            ItemsSource = new[] { L.Get("UI140"), "English" }, SelectedIndex = preferences.Language == "ru" ? 0 : 1 };
        language.SelectionChanged += (_, _) => SavePreferences(preferences with { Language = language.SelectedIndex == 0 ? "ru" : "en" });
        options.Children.Add(Text(L.Get("UI141"), 16)); options.Children.Add(language);
        var motion = new CheckBox { Content = L.Get("UI142"), IsChecked = preferences.ReducedMotion };
        motion.Checked += (_, _) => SavePreferences(preferences with { ReducedMotion = true });
        motion.Unchecked += (_, _) => SavePreferences(preferences with { ReducedMotion = false });
        options.Children.Add(motion);
        var refresh = new CheckBox { Content = L.Get("UI143"), IsChecked = autoRefresh };
        refresh.Checked += (_, _) => autoRefresh = true; refresh.Unchecked += (_, _) => autoRefresh = false; options.Children.Add(refresh);
        var data = new Button { Content = L.Get("UI144") }; data.Click += (_, _) => OpenDataFolder();
        var logs = new Button { Content = L.Get("UI145") }; logs.Click += OpenLogsFolder_Click;
        about.Children.Add(Text("EXPC IPBan Manager · v" + typeof(App).Assembly.GetName().Version!.ToString(3), 18));
        about.Children.Add(Text(L.Get("UI147"), 14, "#A0BAC7"));
        about.Children.Add(new Expander { Header = L.Get("UI148"), Content = Text(manager.LogPath + "\n" + TrustedPresetPath + "\n" + PreferencesPath, 12) });
        AddActions(body, data, logs, Action(L.Get("UI146"), "nav:install", style: "VioletButton"));
    }
    private static string TrustedPresetPath => Infrastructure.Windows.TrustedPresetStore.DefaultFilePath;
}
