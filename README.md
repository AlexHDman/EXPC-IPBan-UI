<p align="center"><img src="assets/IPBan-Hacker.webp" width="100%" alt="EXPC IPBan UI — проверка IP-адреса и блокировка доступа / IP address check and access denial"></p>

# EXPC IPBan UI

[Русский](#ru) · [English](#en)

<a id="ru"></a>
## Русский

**EXPC IPBan UI** — независимый графический интерфейс для управления [IPBan](https://github.com/DigitalRuby/IPBan) в Windows. Он помогает администратору отслеживать неудачные попытки входа и управлять блокировками IP-адресов.

Служба IPBan от Digital Ruby анализирует события входа и блокирует адреса по заданным правилам. EXPC разрабатывает графическую оболочку. Это самостоятельный проект, не связанный с Digital Ruby.

В анимации показаны демонстрационные адреса. Открытый замок обозначает проверку адреса, закрытый — отказ в доступе.

<a id="en"></a>
## English

**EXPC IPBan UI** is an independent Windows interface for [IPBan](https://github.com/DigitalRuby/IPBan). It helps administrators review failed sign-in attempts and manage blocked IP addresses.

Digital Ruby’s IPBan service analyzes sign-in events and blocks addresses according to configured rules. EXPC develops the graphical interface independently and is not affiliated with Digital Ruby.

The animation uses example addresses. An open padlock means the address is being checked. A closed padlock means access was denied.

---

[IPBan · Digital Ruby](https://github.com/DigitalRuby/IPBan) · [EXPC · AlexHDman](https://github.com/AlexHDman)

## License / Лицензия

**Русский.** Собственный код EXPC IPBan UI: Proprietary License — All Rights Reserved.
Copyright (c) 2026 AlexHDman / EXPC. Без письменного разрешения правообладателя
запрещены распространение, модификация и коммерческое использование, кроме прав,
предоставленных законом и условиями GitHub. См. [LICENSE](LICENSE).
Сторонние компоненты сохраняют свои лицензии, включая MIT-лицензию Digital Ruby
IPBan: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

**English.** Original EXPC IPBan UI code: Proprietary License — All Rights Reserved.
Copyright (c) 2026 AlexHDman / EXPC. Redistribution, modification and commercial
use require the copyright holder's written permission, except for rights provided
by law and GitHub's terms. See [LICENSE](LICENSE). Third-party components retain
their respective licenses, including Digital Ruby IPBan's MIT license; see
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## 0.6.8 Development Preview

**Русский.** Windows x64, .NET 10 и WPF. Интерфейс показывает состояние службы,
конфигурации 6-24-30, доверенных адресов и правил Windows Firewall. Постоянные
и текущие автоматические блокировки показаны отдельно. Поддерживаются импорт
и экспорт локального списка в TXT, просмотр журналов и экспорт карточки защиты.
Эти сценарии проверяются на синтетических данных. Каналы Stable/Frontier видны
на странице восстановления. Переключение и откат из интерфейса отключены.

**English.** Windows x64, .NET 10 and WPF. The interface reports service status,
the 6-24-30 profile, trusted addresses and Windows Firewall coverage. Permanent
blocks and current automatic bans are shown separately. The UI supports local
TXT list import/export, log viewing and protection-card export. Automated
checks use synthetic data. The recovery page displays Stable and Frontier
channels. Switching and rollback from the UI are disabled.

Build and test from the repository root with the Windows .NET 10 SDK:

```powershell
dotnet restore EXPC-IPBan.sln --configfile NuGet.Config
dotnet build EXPC-IPBan.sln -c Release --no-restore
dotnet test EXPC-IPBan.sln -c Release --no-build --no-restore
```

## Скриншоты / Screenshots

Offscreen WPF, 1440×940, синтетические данные. Нажми на миниатюру, чтобы открыть
оригинал. / Offscreen WPF with synthetic data. Click a thumbnail for the original.

| Русский | English |
| --- | --- |
| <a href="assets/screenshots/ru-home.png"><img src="assets/screenshots/ru-home.png" width="360" alt="Главная"></a> | <a href="assets/screenshots/en-home.png"><img src="assets/screenshots/en-home.png" width="360" alt="Home"></a> |
| <a href="assets/screenshots/ru-whitelist.png"><img src="assets/screenshots/ru-whitelist.png" width="360" alt="Белые списки"></a> | <a href="assets/screenshots/en-whitelist.png"><img src="assets/screenshots/en-whitelist.png" width="360" alt="Trusted Lists"></a> |
| <a href="assets/screenshots/ru-maintenance.png"><img src="assets/screenshots/ru-maintenance.png" width="360" alt="Обновление и восстановление"></a> | <a href="assets/screenshots/en-maintenance.png"><img src="assets/screenshots/en-maintenance.png" width="360" alt="Update and Recovery"></a> |

## Известные проблемы / Known Issues

**Русский.** В тесте экспорта карточки защиты на английском ранее наблюдалось
редкое расхождение байтов PNG. Оно не повторилось в 20 последовательных
прогонах. Причина пока не установлена. Строгое сравнение байтов остаётся в тесте.

**English.** The English protection-card export test previously observed an
intermittent PNG byte mismatch. It did not recur in 20 consecutive runs. The
cause is still unknown. The test continues to require exact byte equality.
