# AGENTS.md

## Проект

**AI Assistant** — MCP-сервер (Model Context Protocol) для Altium Designer (любой версии).
Плагин реализован как панель Altium (C#/.NET), которая:
- регистрируется через файл `AI Assistant.ins` (секция `PanelInfo`)
- показывает WPF-интерфейс в стиле Claude Code/OpenCode с командной строкой
- запускает HTTP MCP-сервер (JSON-RPC 2.0 + SSE) на `http://localhost:9100/`
- предоставляет инструменты для работы с PCB/SCH через API `Altium.SDK`

## Ключевые файлы

| Файл | Назначение |
|---|---|
| `Main.cs` | Точка входа плагина. `IPluginFactory`/`PluginFactory` **обязательно** в `namespace CSharpPlugin` (Altium ищет именно там). `AIAssistantServerModule` регистрирует панель через `AddServerView()` + `GlobalVars.Client.AddServerView()` |
| `MCPanel.cs` | Класс панели: `MCPanel : ServerPanelView, IDisposable` (аналог `PcbPanel.cs` в LEVIN) |
| `MCPanelForm.cs` | WinForms-форма `ServerPanelForm`, хостит WPF-контрол через `ElementHost` |
| `CommandExecutor.cs` | Обработчик команд панели (`Func<string,string>`), обёртки над `AltiumHelper`/`MCPServer` |
| `Controls\AIAssistantControl.cs` | **Отдельный WPF-проект `AI.Assistant.Controls`**: `UserControl` в стиле Claude Code/OpenCode, построен в коде (без XAML). Получает `Func<string,string>` для выполнения команд. Тёмная тема, hero-режим с заголовком "Altium AI" + центр-ввод, при вводе переключается в chat-режим (вывод сверху, ввод снизу) |
| `MCPClient.cs` | `MCPServer` — HTTP-сервер (HttpListener, SSE, JSON-RPC 2.0) |
| `MCPTools.cs` | Реестр MCP-инструментов (`MCPToolRegistry`) |
| `AltiumHelper.cs` | Обёртки над Altium.SDK (PCB, SCH, проект) |
| `MCPSettings.cs` | Настройки: порт, автостарт, путь лога, имя сервера |
| `Commands.cs` | Статический доступ к панели |
| `AI Assistant.ins` | Регистрация сервера и панели в Altium |
| `AI.Assistant.csproj` | Сборка + PostBuildEvent-деплой в папку расширений Altium |
| `Controls\AI.Assistant.Controls.csproj` | WPF-библиотека контролов (`AI.Assistant.Controls.dll`), копируется в выход/деплой через ProjectReference |

## Сборка и деплой

```powershell
dotnet build "AI Assistant.sln"
```

- Target: **.NET Framework 4.8**, `x64`
- Выход: `__out__\standalone\`
- `PostBuildEvent` копирует DLL + `.ins` + `.rcs` + `.config` + `Altium.SDK.dll` + `Newtonsoft.Json.dll` в `$(ExtensionDeployDir)` (папка расширений конкретной установки Altium)
- **Важно**: `Altium.SDK.dll` должен попадать и в выходную папку, и в папку расширений — иначе Altium не сможет загрузить сборку (`Private=True`)
- После сборки **перезапустить Altium Designer** — иначе новая DLL не подхватится (файл заблокирован)

## Критичные требования (опыт из багов)

1. **`IPluginFactory` и `PluginFactory` ОБЯЗАТЕЛЬНО в `namespace CSharpPlugin`** — иначе Altium не найдёт точку входа и панель не появится.
2. **`Altium.SDK.dll` версия** — должна совпадать с версией установленного Altium (см. `PublicKeyToken`/`Version` в `.csproj`). Ссылку держать `SpecificVersion=True`.
3. **Проверка панели** — она появляется в `View → Panels → PCB` (категория задана в `.ins`: `Category = '&PCB'`).
4. **Имя панели** в `.ins` (`Name`) должно совпадать с `PanelName` в классе панели.
5. **НЕ коммитить после каждого изменения** — только по явной просьбе пользователя.

## Ссылочные проекты

- **Панель-аналог**: `D:\github\LEVIN` (BolidAssyMaker) — эталонная регистрация панели: `PcbPanel.cs`, `Main.cs`, `BolidAssyMaker.ins`. Оттуда взяты паттерны: отдельный файл для `ServerPanelView`, `IDisposable`, null-проверка перед `AddServerView`.
- **Другой MCP-сервер**: `D:\github\altium-mcp` — Python-реализация MCP (`.dxt` расширение, `server/main.py`, `AltiumScript/`). Полезен для сравнения набора MCP-инструментов и схемы работы с Altium через скрипты.

## Архитектура MCP

- Транспорт: HTTP + Server-Sent Events (SSE) на `http://localhost:<port>/`
  - `GET /sse` — подключение клиента
  - `POST /messages` — JSON-RPC 2.0 запросы (`initialize`, `tools/list`, `tools/call`, ...)
  - `GET /health` — статус
- Инструменты регистрируются в `MCPToolRegistry` (см. `MCPTools.cs`)
- Доступ к Altium: `AltiumHelper` (обёртки над `DXP`, `PCB`, `SCH`, `EDP`)

## Конвенции

- Язык UI-строк: английский (стиль Claude Code)
- Комментарии в коде — только по необходимости
- Namespace: `AI.Assistant`
- Сборка: `AI.Assistant.dll`
- Лог сервера: `%ProgramData%\AI Assistant\ai_assistant.log`
