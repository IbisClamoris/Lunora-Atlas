# Lunora Atlas

A visual-first project workspace in the Lunora ecosystem.

## Product direction
Atlas combines project management, visual planning, reference libraries, task execution and an assistant in one connected workspace. Tasks are one part of a project, not the whole product.

## Current milestone
- Local project creation, editing, renaming and deletion.
- Project descriptions and task association by project name.
- Reference library for each project.
- Multi-file attachment for images, screenshots, PDFs, documents, spreadsheets, presentations, video and archives.
- Files are copied into Atlas local storage so references remain available if the original file is moved or deleted.
- Reference categories and comments.
- Image thumbnails for supported formats.
- Open or remove individual references.
- Existing Dayline tasks and daily planner remain available during the transition.

## Architecture
- Lunora.Dayline.Core: task, project and reference domain models; local JSON persistence; planning rules.
- Lunora.Dayline.Api: loopback-only local API for tasks, projects, references and schedules.
- Lunora.Dayline.Desktop: native WinUI 3 workspace.
- Project references are stored under %LOCALAPPDATA%\Lunora\Dayline\References.
- Project metadata is stored in projects.json; existing tasks remain in tasks.json.

## Privacy and safety
- Local-first storage.
- API binds only to 127.0.0.1.
- API write operations require the local bearer token.
- Reference files are copied locally; no upload to cloud services occurs.
- Deletion of a project or reference requires confirmation in the desktop UI.

## Next planned milestones
1. Project workspace overview and project-specific task board.
2. Visual canvas with editable nodes, connectors, groups and reference cards.
3. Mind maps, flowcharts, architecture diagrams and project roadmaps.
4. Timeline and Gantt-style dependencies.
5. Link tasks and milestones to canvas nodes and reference files.
6. Assistant-generated project structures and diagrams with user approval.

## Build
`dotnet build .\Lunora.Dayline.sln -c Debug`

## Run
- Desktop: `Run-Dayline.ps1`
- Local API: `start-dayline-bridge.ps1`

The internal Dayline storage folder and project namespaces are retained for compatibility while the product is rebranded as Lunora Atlas.


## Project workflow

Project workspaces support project stages with descriptions, optional dates, and lifecycle statuses, plus a Kanban board for project tasks. The board uses the existing task statuses and task store; moving a card changes the same task status used throughout Atlas. Stage data is stored locally per project. Tasks can be assigned to a stage from the task editor or the Kanban card; deleting a stage clears those assignments but preserves the tasks.


### Временная шкала проекта

Рабочее пространство проекта включает временную шкалу (Timeline):
- этапы отображаются полосами по датам начала и завершения;
- цвет этапа отражает его статус;
- задачи со сроками отображаются маркерами контрольных дат;
- временной диапазон строится автоматически по датам этапов и задач;
- исходные даты и статусы берутся из существующих хранилищ, отдельное дублирование данных не создаётся.

Для задач пока отображается срок как контрольная точка: отдельной даты начала задачи в модели ещё нет.


### Планирование длительности задач

У задачи теперь есть необязательные даты начала и завершения (StartsAt, EndsAt), отдельно от дедлайна DueAt:
- даты редактируются в карточке задачи;
- можно очистить каждую дату независимо;
- проверяется, что дата завершения не раньше даты начала;
- временная шкала показывает интервал задачи полосой, а дедлайн отдельным маркером;
- старые задачи без новых полей продолжают загружаться благодаря nullable-полям с значениями по умолчанию.


## Зависимости задач

Задачи одного проекта могут иметь несколько задач-предшественников. Система проверяет циклические зависимости и запрещает связывать задачи из разных проектов. На доске отображаются блокирующие предшественники и конфликты дат; зависимости между задачами, привязанными к узлам визуального полотна, отображаются отдельными янтарными связями. При удалении задачи её зависимости очищаются.


## Управление последовательностью работ

При попытке завершить задачу с незавершёнными предшественниками доска показывает предупреждение и сохраняет прежний статус. Карточки показывают задачи, которые разблокируются после выполнения текущей, а также принадлежность к рассчитанному критическому пути проекта. Критический путь вычисляется по DAG зависимостей; длительность берётся из дат начала/окончания, а для задач без диапазона дат используется оценка в один день.


## Аналитика проекта

Рабочее пространство проекта показывает общий процент завершённых задач, количество просроченных и заблокированных задач, завершённые этапы, прогресс задач по каждому этапу и прогноз даты завершения. Прогноз строится по дедлайнам или датам окончания незавершённых задач критического пути; при неполных датах выводится условная оценка с явной пометкой.


### Уточнённый расчёт критического пути

Критический путь рассчитывается по длительности задач и зависимостям: сначала используется оценка в минутах, затем диапазон дат, а при отсутствии обоих значений применяется явно заданная базовая оценка в один рабочий день. Завершённые задачи имеют нулевую оставшуюся длительность. Прогноз строится по оставшейся длительности критического пути в рабочем календаре с понедельника по пятницу, 09:00–17:00.


## Ресурсы и загрузка проекта

У задачи есть плановая оценка времени, фактически затраченное время и текстовое поле исполнителя. Аналитика проекта показывает суммарный план/факт, учёт фактического времени по задачам, распределение плановой нагрузки на ближайшие четыре недели и суммарную оценку по исполнителям. Старые записи задач совместимы: новые поля необязательны.


### Планирование задач из аналитики

Для каждой незапланированной задачи в категории «Без даты» доступен выбор даты и действие «Запланировать». Выбранный день записывается как рабочий интервал задачи с 09:00 до 17:00; существующий дедлайн не изменяется. После сохранения пересчитываются недельная загрузка, временная шкала и аналитика.


## Core regression checks

Run the package-free regression harness:

dotnet run --project .\tests\Lunora.Dayline.Tests -c Debug

The checks use isolated temporary directories and do not modify the user's local Atlas data.
