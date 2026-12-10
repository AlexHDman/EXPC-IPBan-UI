using EXPC.IPBanManager.Core;
using System.Windows;
using System.Windows.Controls;

namespace EXPC.IPBanManager.App;

public partial class MainWindow
{
    private VersionChannel selectedDevelopmentChannel = VersionChannel.Stable;
    private UIElement VersionManagementPanel()
    {
        string T(string ru,string en)=>L.Language=="ru"?ru:en;
        var body=new StackPanel { Name="VersionChannelPanel", Margin=new(0,12,0,0) };
        var catalog=new VersionCatalog(manager.VersionPackages);
        var stable=catalog.Select(VersionChannel.Stable);var frontier=catalog.Select(VersionChannel.Frontier);
        body.Children.Add(Text(T("Управление версиями IPBan","IPBan version management"),18));
        body.Children.Add(Rows((T("Установлена","Installed"),snapshot.DisplayVersion),
            (T("Версия процесса","Running version"),T("Не подтверждена независимо","Not independently verified")),
            ("Stable",stable?.Version??"4.1.0"),("Frontier",frontier?.Version??"4.2.0"),
            (T("Пакет Stable","Stable package"),stable==null?T("Каталог ещё не проверен","Catalog not checked"):stable.IntegrityVerified?T("Проверен","Verified"):T("Не проверен в cache","Not verified in cache")),
            (T("Пакет Frontier","Frontier package"),frontier is {Available:true}?T("Доступен; проверка не завершена","Available; verification incomplete"):T("Binary недоступен","Binary unavailable")),
            (T("Совместимость SQLite","SQLite compatibility"),"UNKNOWN"),
            (T("Rollback cache","Rollback cache"),T("Не подтверждён","Not verified"))));
        var selection=new ComboBox {Name="VersionChannelSelector",MinHeight=36,SelectedIndex=(int)selectedDevelopmentChannel,Margin=new(0,8,0,8)};
        selection.Items.Add("Stable");selection.Items.Add("Frontier");
        selection.SelectionChanged+=(_,_)=>selectedDevelopmentChannel=(VersionChannel)selection.SelectedIndex;
        body.Children.Add(selection);
        string frontierReason=frontier is {Available:true}?T("Production-адаптер и совместимость не сертифицированы","Production adapter and compatibility are not certified"):
            T("Исходники доступны / официальный Windows binary недоступен","Source available / official Windows binary unavailable");
        body.Children.Add(Text(frontierReason,14,"#C6AD78"));
        body.Children.Add(Text(T("Проверка package cache и здоровья процесса не завершена — UNKNOWN, не READY.","Package cache and running-process health have not been verified — UNKNOWN, not READY."),13,"#92ADB7"));
        foreach(var action in new[]{(T("Перейти на Frontier","Switch to Frontier"),"GoldButton",frontierReason),
            (T("Вернуться на стабильную версию","Return to Stable"),"PrimaryEmeraldButton",T("Нет проверенного snapshot/пути сохранения новой истории банов","No verified snapshot/path preserving new ban history"))}) {
            var button=new Button{Name=action.Item2=="GoldButton"?"SwitchToFrontier":"ReturnToStable",Content=action.Item1,IsEnabled=false,ToolTip=action.Item3,Style=(Style)FindResource(action.Item2),HorizontalAlignment=HorizontalAlignment.Left};
            body.Children.Add(button);body.Children.Add(Text(action.Item3,13,"#92ADB7"));
        }
        return body;
    }
}
