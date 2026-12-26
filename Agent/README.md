# Deroute Agent Queue

Встроенная очередь заданий для внешних агентов (например, DeepSeek Harness, Claude Code, Codex или любого клиента, умеющего делать HTTP-запросы). MCP и совместная работа не используются: приложение само поднимает локальный HTTP API на `127.0.0.1`, а агент забирает задания из очереди по API-ключу.

## Как это работает

1. Пользователь открывает в Deroute меню **Agents → Task queue & journal...**, пишет задание и при желании указывает область на холсте кнопкой **Select area by frame...**.
2. Задание попадает в очередь со статусом `pending`.
3. Внешний агент (харнесс) получает URL и API-ключ, проверяет очередь, забирает задание, смотрит контекст и загруженную картинку, меняет сущности и завершает задание.
4. В окне **Agent Queue** видны очередь и журнал: кто взял задание, какие сущности созданы/изменены/удалены, сообщения агента, результат или ошибка.

## Включение API

- **Agents → Agent API settings...** (или кнопка **API settings...** в окне очереди).
- Включите **Enable agent API**. По умолчанию API выключен.
- Порт по умолчанию `43127`, адрес только `127.0.0.1` (снаружи машины API недоступен).
- API-ключ генерируется при первом запуске. Его можно перегенерировать кнопкой **Generate**.
- Кнопка **Copy connection info** копирует URL и ключ в виде:

```text
Deroute Agent API
Endpoint: http://127.0.0.1:43127/api/agent/v1
Authorization: Bearer dr_...
```

В окне очереди есть чекбокс **API enabled** и строка состояния `API: running ...` / `API: disabled` / `API: error ...`.

Файлы состояния лежат в `%LOCALAPPDATA%\Deroute\Agents\`:

- `api.json` — настройки API (порт, ключ, включён ли сервер);
- `queue.json` — задания и журнал.

Каталог можно переопределить переменной окружения `DEROUTE_AGENT_DATA` (полезно для тестовых запусков).

## Аутентификация

Каждый запрос к `/api/agent/v1/*` должен содержать ключ:

```http
Authorization: Bearer <API key>
```

или

```http
X-Api-Key: <API key>
```

Без ключа сервер отвечает `401`. Ключ один на экземпляр приложения; для журнала агент может передавать свой имя в `X-Agent-Name` и id задания в `X-Agent-Task` (см. ниже).

## Базовый URL

```text
http://127.0.0.1:43127/api/agent/v1
```

Все ответы — JSON (кроме картинки), успешные содержат `"ok": true`, ошибки — `"ok": false, "error": "..."`. Ошибки валидации — `400`, неверный ключ — `401`, не найдено — `404`, неподходящее состояние задания — `409`.

Быстрая проверка (PowerShell):

```powershell
$base = 'http://127.0.0.1:43127/api/agent/v1'
$key  = 'dr_...'   # из Copy connection info
$h = @{ Authorization = "Bearer $key" }

Invoke-RestMethod -Headers $h "$base/ping"
Invoke-RestMethod -Headers $h "$base/context"
```

`curl`:

```bash
curl -s -H "Authorization: Bearer $KEY" http://127.0.0.1:43127/api/agent/v1/tasks?status=pending
```

## Очередь заданий

### Статусы

`pending` → `in_progress` → `completed` | `failed`, также есть `canceled` (отменено пользователем в UI). Задание из `failed`/`canceled`/`completed` можно вернуть в очередь кнопкой **Return to queue** (или `POST /tasks/{id}/release`). После перезапуска приложения задания, которые были `in_progress`, автоматически возвращаются в `pending`.

### Поля задания

```json
{
  "id": 1,
  "prompt": "Найти все переходные отверстия в выделенной области...",
  "area": { "x": 100, "y": 200, "width": 300, "height": 150 },
  "status": "pending",
  "claimedBy": null,
  "result": null,
  "error": null,
  "attempts": 0,
  "createdAt": "2026-12-26T08:25:40.868Z",
  "updatedAt": "2026-12-26T08:25:40.868Z",
  "claimedAt": null,
  "finishedAt": null
}
```

- `area` — прямоугольник в **Lambda-координатах**; `null` означает весь холст.
- `prompt` — текст задания.
- `attempts` — сколько раз агент брал задание.

### Эндпоинты

| Метод | Путь | Назначение |
|---|---|---|
| GET | `/ping` | Проверка сервера и сводка очереди |
| GET | `/tasks?status=pending` | Список заданий; `status` может быть `pending`, `in_progress`, `completed`, `failed`, `canceled`, `all`; можно добавить `limit` |
| GET | `/queue` | То же, что `GET /tasks` |
| GET | `/tasks/{id}` | Одно задание |
| POST | `/tasks/claim` | Взять самое старое `pending`-задание (или конкретное: `{"taskId": 3}`); тело: `{"agent": "harness-name"}` |
| POST | `/tasks/{id}/claim` | Взять конкретное задание |
| POST | `/tasks/{id}/log` | Сообщение в журнал: `{"message": "...", "level": "info"}` |
| POST | `/tasks/{id}/complete` | Завершить: `{"result": "что сделано"}` |
| POST | `/tasks/{id}/fail` | Провалить: `{"error": "причина"}` |
| POST | `/tasks/{id}/release` | Вернуть в очередь: `{"reason": "..."}` |
| GET | `/journal?after={id}&taskId={id}&limit=100` | Журнал (по возрастанию id); `after` — id последней полученной записи для инкрементального опроса |
| GET | `/context` | Состояние холста, масштаб, список типов сущностей, счётчики |
| GET | `/canvas/image?...` | Загруженная картинка (PNG), см. ниже |
| GET | `/entities` | Все сущности (плоский список, `parentId` задаёт иерархию) |
| GET | `/entities/{id}` | Одна сущность |
| POST | `/entities` | Создать сущность |
| PATCH | `/entities/{id}` | Изменить указанные поля сущности |
| DELETE | `/entities/{id}` | Удалить сущность и всё её поддерево |
| GET | `/selection` | Текущее выделение (`selectedIds`) |
| POST | `/selection` | `{"ids":["e1","e2"], "mode":"replace"}`; режимы `replace`, `add`, `remove`, `clear` |
| GET | `/` | Краткая справка по эндпоинтам |

`POST /tasks/claim` без тела тоже работает. Если `pending`-заданий нет, возвращается `404` с `counts`.

### Рекомендуемый цикл агента

1. `GET /tasks?status=pending` — проверить очередь.
2. `POST /tasks/claim` с `{"agent":"<имя>"}` — атомарно взять самое старое задание (два агента не получат одно и то же).
3. `GET /context`, `GET /entities`, при необходимости `GET /tasks/{id}`.
4. Если в задании есть `area` или нужна деталь — запросить картинку:
   `GET /canvas/image?taskId={id}&maxSize=1600` (или свои `x,y,width,height` в пикселях исходного изображения).
5. Выполнить работу через `/entities` и `/selection`. В заголовках полезно передавать:
   - `X-Agent-Name: <имя агента>`;
   - `X-Agent-Task: <id задания>` — тогда все изменения сущностей попадут в журнал под этим заданием.
   Если `X-Agent-Task` не передан, а в работе ровно одно `in_progress`-задание, изменения привязываются к нему автоматически.
6. По ходу делать записи `POST /tasks/{id}/log`.
7. В конце обязательно `POST /tasks/{id}/complete` с результатом либо `POST /tasks/{id}/fail` с причиной. Если не получается выполнить — `release`.

За один раз рекомендуется вести только одно активное задание. Зависших агентов можно отменить/вернуть в очередь кнопками окна **Agent Queue**.

## Сущности

### Поля сущности в JSON

```json
{
  "id": "e1",
  "type": "ViasInput",
  "label": "IN1",
  "parentId": null,
  "lambdaX": 10,
  "lambdaY": 20,
  "lambdaEndX": 0,
  "lambdaEndY": 0,
  "lambdaWidth": 1,
  "lambdaHeight": 1,
  "priority": 3,
  "widthOverride": 0,
  "colorOverride": "Black",
  "fontOverride": null,
  "labelAlignment": "GlobalSettings",
  "pathPoints": [],
  "traverseBlackList": [],
  "module": null,
  "visible": true,
  "selected": false
}
```

- `id` — стабильный идентификатор в пределах сеанса (`e1`, `e2`, ...). После повторной загрузки XML/перезапуска id могут быть выданы заново — список всегда доступен в `GET /entities`.
- `type` — имя `EntityType` (см. `GET /context`): `ViasInput`, `ViasOutput`, `ViasInout`, `ViasConnect`, `ViasFloating`, `ViasPower`, `ViasGround`, `WireInterconnect`, `WirePower`, `WireGround`, `CellNot`, `CellBuffer`, `CellMux`, `CellLogic`, `CellAdder`, `CellBusSupp`, `CellFlipFlop`, `CellLatch`, `CellOther`, `UnitRegfile`, `UnitMemory`, `UnitCustom`, `Beacon`, `Region`, `Layer`.
- Все координаты и размеры — в **Lambda** (`lambdaX/lambdaY` — начало/центр, `lambdaEndX/lambdaEndY` — конец провода, `lambdaWidth/lambdaHeight` — размер ячейки/сущности).
- Входные синонимы: `x`, `y`, `endX`, `endY`, `width`, `height` (они же принимаются в `POST`/`PATCH`).
- `pathPoints` — массив `{ "x": ..., "y": ... }` или `[x,y]` (также принимается плоский список чисел `[x1,y1,x2,y2,...]`). Для `Region` нужно минимум 3 точки.
- `colorOverride` — имя цвета или `#RRGGBB`; `null`/пустая строка сбрасывают переопределение.
- `traverseBlackList` — массив имён `EntityType`.
- `parentId` — id родителя (слой, Region и т.п.), `null` — корень. При изменении `parentId` сущность переносится в другое поддерево.
- При создании (`POST /entities`) обязателен только `type`; остальные поля получают значения по умолчанию из текущих настроек Deroute (цвета/приоритеты/размеры для соответствующего типа). Для `Region` обязательны `pathPoints` (≥3 точек), для cell/unit-типов `lambdaWidth` и `lambdaHeight` должны быть > 0.
- `PATCH /entities/{id}` меняет только переданные поля; неизвестное поле возвращает `400`.
- `DELETE /entities/{id}` удаляет сущность со всеми потомками и возвращает `deletedIds`.
- `GET /entities?type=Vias` (имя типа) — необязательный фильтр по типу.

Создание перехода:

```powershell
$body = '{"type":"ViasInput","label":"IN1","lambdaX":10,"lambdaY":20}'
Invoke-RestMethod -Method Post -Headers $h -ContentType 'application/json' -Body $body "$base/entities"
```

Создание провода и обновление:

```powershell
$wire = '{"type":"WireInterconnect","lambdaX":10,"lambdaY":20,"lambdaEndX":100,"lambdaEndY":20}'
Invoke-RestMethod -Method Post -Headers $h -ContentType 'application/json' -Body $wire "$base/entities"

Invoke-RestMethod -Method Patch -Headers $h -ContentType 'application/json' `
  -Body '{"label":"INPUT_1","colorOverride":"#00AA00"}' "$base/entities/e1"
```

Регион:

```json
{"type":"Region","label":"Zone","pathPoints":[{"x":0,"y":0},{"x":10,"y":0},{"x":10,"y":10}],"colorOverride":"Red"}
```

## Контекст и картинка

`GET /context`:

```json
{
  "ok": true,
  "canvas": {
    "imageLoaded": true,
    "imageWidth": 4000,
    "imageHeight": 2966,
    "lambda": 5,
    "entityCount": 120,
    "vias": 60,
    "wires": 40,
    "cells": 20,
    "selectedIds": ["e1", "e2"],
    "destinationId": null,
    "units": "Lambda coordinates; image pixels = lambda * canvas.lambda; task areas are in Lambda units."
  },
  "entityTypes": ["ViasInput", "..."],
  "labelAlignments": ["GlobalSettings", "..."],
  "taskStatuses": ["pending", "in_progress", "completed", "failed", "canceled"],
  "taskCounts": { "pending": 1, "inProgress": 0, "completed": 0, "failed": 0, "canceled": 0, "total": 1 }
}
```

Перевод Lambda ↔ пиксели исходной картинки: `пиксель = lambda * canvas.lambda`. Область задания (`area`) задана в Lambda.

### `GET /canvas/image`

Возвращает PNG. Работает и для обычного режима картинки, и для оптимизированного tilemap-режима.

Параметры (все необязательные):

| Параметр | Смысл |
|---|---|
| `taskId` | Если у задания есть `area`, вырезать картинку по этой области (в пикселях, с округлением и обрезкой по границам изображения) |
| `x`, `y`, `width`, `height` | Явная область вырезки в **пикселях исходного изображения**; можно указать частично (по умолчанию — от 0 до края) |
| `padding` | Расширить область вырезки на N пикселей со всех сторон (по умолчанию 0) |
| `maxSize` | Уменьшить результат так, чтобы максимальная сторона была не больше N (16..8192), пропорции сохраняются; без параметра — исходный масштаб |

Если одновременно указаны `taskId` и `x/y/...`, приоритет у явной вырезки. Заголовки ответа: `X-Image-Original-Width/Height`, `X-Image-Source-X/Y/Width/Height`, `X-Image-Width/Height` (размер PNG), `X-Image-Lambda`. Без загруженной картинки — `404`.

Пример: сохранить уменьшенный фрагмент задания в файл и посмотреть его инструментом просмотра изображений:

```powershell
Invoke-WebRequest -Headers $h -OutFile task1.png "$base/canvas/image?taskId=1&maxSize=1600"
```

## Журнал

`GET /journal` возвращает записи по возрастанию `id`:

```json
{
  "id": 5,
  "timestamp": "2026-12-26T08:26:49.019Z",
  "taskId": 1,
  "agent": "test-harness",
  "kind": "entity.create",
  "level": "info",
  "message": "Created ViasInput e1 (\"IN1\")."
}
```

Виды записей (`kind`): `task.added`, `task.claimed`, `task.completed`, `task.failed`, `task.canceled`, `task.requeued`, `task.deleted`, `agent.message`, `entity.create`, `entity.update`, `entity.delete`, `api.started`, `api.stopped`, `api.error`.

Изменения сущностей через API логируются автоматически. Для привязки к заданию используйте заголовок `X-Agent-Task: <id>` (или `POST /tasks/{id}/log`); имя агента — `X-Agent-Name` или поле `agent` в теле запроса. Журнал также виден в окне **Agent Queue** (колонки Time, #, Agent, Event, Message; ошибки подсвечиваются красным, предупреждения — оранжевым).

В списке журнала показывается только сокращённая строка события. Клик по событию открывает его полный текст в панели подробного просмотра справа: время, задание, агент, тип события, сообщение, а для `task.completed` / `task.failed` — полный результат или ошибку задания (даже если запись журнала старая и содержит только сокращение). Кнопка **Copy text** копирует подробный текст, **Open in window...** или двойной клик открывает его в отдельном окне с прокруткой. При поступлении новых событий выбранное событие и его подробный просмотр сохраняются.

## Ограничения первой версии

- API слушает только loopback (`127.0.0.1`), без TLS; ключ и очередь хранятся локально в `%LOCALAPPDATA%`.
- Сервер встроен в запущенный Deroute: при закрытии приложения API останавливается. Очередь и журнал сохраняются.
- `in_progress`-задания не имеют heartbeat-таймаута; вернуть зависшее задание в очередь можно кнопкой в окне очереди или `POST /tasks/{id}/release`.
- Полный набор CRUD-операций над сущностями доступен через API; команды меню Deroute (трассировка, автотрассировка проводов, merge/align и т.п.) отдельными эндпоинтами не вызываются — агент может добиться результата, изменяя сущности напрямую.

## Готовый промпт для харнесса

См. [`HarnessPrompt.md`](HarnessPrompt.md) — текст с алгоритмом работы агента с очередью; подставьте URL и ключ из **Copy connection info**.
