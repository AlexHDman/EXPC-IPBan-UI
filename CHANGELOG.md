# История версий / Version history

[Русский README](README.md) · [English README](README_EN.md)

Версии ниже относятся к EXPC IPBan UI. Digital Ruby IPBan использует собственную нумерацию версий.
The versions below refer to EXPC IPBan UI. Digital Ruby IPBan has its own version numbering.

## 0.7.0 — тестовая сборка / Test build

- Диагностика RDP и Windows Firewall в режиме чтения, включая настроенный порт, TCP listener и активные профили.
- Проверка разблокировки IPv4/IPv6 по правилам IPBan. Два последовательных наблюдения без адреса и необработанного запроса нужны для подтверждения.
- Аналитика подсетей /24 и /64 на основе сохранённой истории.
- Ограничение вывода процессов, тайм-ауты, отмена и управление собственным деревом процессов.
- Проверка PARTIAL: 727/727 тестов, установка и запуск в Sandbox прошли. Светлая тема, физический DPI, real-engine unban и история после перезапуска ожидают приёмки. Полевые конфигурации RDP и дополнительные варианты дочерних процессов также требуют проверок.

- Read-only RDP and Windows Firewall diagnostics, including the configured port, TCP listener and active profiles.
- IPv4/IPv6 unban confirmation against IPBan rules requires two consecutive clear observations and a processed inbox.
- /24 and /64 subnet analytics from existing history.
- Bounded process output, timeout, cancellation and scoped process-tree management.
- Acceptance PARTIAL: 727/727 tests, Sandbox installation and launch passed. Light theme, physical DPI, real-engine unban and restart history remain pending, along with expanded RDP and child-process checks.

## 0.6.10 — деинсталляция / Uninstallation

Подтверждённое удаление Manager очищает проверенную службу IPBan, её локальные правила и распознанные файлы продукта. Обновление сохраняет службу и данные. 8/8 сценариев Windows Sandbox прошли с IPBan Free 4.1.0, включая занятый файл и удаление после перезагрузки. Последний прогон регрессии: 710/710.

Confirmed Manager uninstall removes the verified IPBan service, associated local rules and recognized product files. Upgrades preserve the running service and data. All eight Windows Sandbox scenarios passed using IPBan Free 4.1.0, including a locked file and delayed deletion after restart. Final regression run: 710/710.

## 0.6.9 — рабочая версия / Deployed version

По подтверждению владельца, версия развёрнута на его серверах. История повторных попыток с порогом отображения 2 за весь период, счётчики по дням, отметка «Возвращался», данные последнего входа, активные блокировки и сохранённая история банов.

The owner confirms deployment across their servers. Repeated attempt history with a display threshold of two across retained history, daily counts, Returning marker, latest failed attempt, active blocks and retained ban history.

## 0.6.8 — Development Preview

Публичный исходный код на ветке main. Базовый интерфейс защиты, диагностики, доверенных списков, блокировок, журналов и восстановления.

Public source on main. Baseline protection, diagnostics, trusted lists, blocks, logs and recovery interface.

Установщики новых версий остались локальными. / Newer installers remain local.
