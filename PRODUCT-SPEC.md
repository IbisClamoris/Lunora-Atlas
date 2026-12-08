# Lunora Atlas product specification

## Product promise
A visual-first project workspace where projects, plans, diagrams, tasks, documents and references remain connected. The user should be able to describe an outcome and have Atlas create an editable project structure, not merely a checklist.

## Core experiences
- Projects: outcomes, descriptions, stages, tasks, milestones, blockers and status.
- Reference library: images, screenshots, PDFs, documents, spreadsheets, presentations, video and archives attached to a project, task, stage or canvas element.
- Visual canvas: editable mind maps, flowcharts, architecture diagrams, roadmaps and freeform boards.
- Boards: Kanban workflows with connected tasks.
- Timeline: schedules, milestones, dependencies and Gantt-style planning.
- Documents: briefs, notes, requirements and decisions.
- Assistant: create project structures, summarize references, suggest relationships, update plans and explain blockers.

## Reference principles
- Copy selected files into local Atlas storage; never depend solely on their original path.
- Preserve the original filename and extension.
- Store category, notes, added date and optional links to a task or canvas node.
- Allow multiple files per action.
- Preview common image formats in the app and open other formats with the system's default application.
- Never send references to external services without explicit user consent.

## Visual canvas principles
- Canvas objects are structured, editable data, not a flattened screenshot.
- Nodes may represent goals, phases, tasks, decisions, references or notes.
- Connectors express dependencies or conceptual relationships.
- Canvas objects can link to project tasks and reference files.
- AI-generated diagrams must remain editable and preserve links to source project data.

## Human approval boundaries
- May do automatically: draft a project structure, suggest tasks, categorize references, create a proposed diagram.
- Ask first: delete project data, move deadlines, mark tasks complete based on inference, overwrite reference files, or send content to external services.

## Current implementation status
- Project CRUD and descriptions.
- Local project-reference storage and attachment UI.
- Task data compatibility with existing Dayline storage.
- First-pass assistant and daily planning are retained.
- Visual canvas, project stage management and Kanban boards are implemented; timeline and Gantt-style planning remain planned.


## Project workflow: stages and Kanban

Project workspaces include a persistent stage list. Each stage stores its name, description, optional start and end dates, status (Planned, Active, Completed, OnHold), and ordering. Stage data is stored locally per project in the ProjectStages directory.

Each project also has a Kanban board backed by the existing task store. Tasks assigned to the selected project are grouped into Inbox, Planned, InProgress, and Completed lanes. Changing a task's lane updates its existing task status, so the board and the main task views stay consistent. Cancelled tasks are intentionally excluded from the board. Tasks can also be assigned to one project stage from the task editor or directly from a Kanban card. The optional StageId is persisted with the task; legacy tasks without a stage remain valid. Deleting a stage clears its task assignments without deleting the tasks.

The local API exposes stage CRUD endpoints under /api/projects/{id}/stages.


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


## Архитектурный фундамент Atlas 0.2

Текущая архитектура разделена на Core, API и Desktop. Для проверки критичных правил Core добавлен отдельный проект tests/Lunora.Dayline.Tests без внешних тестовых пакетов: проверки запускаются локально командой dotnet run --project .\tests\Lunora.Dayline.Tests -c Debug.

Покрытые сценарии:
- сохранение новых полей планирования задачи;
- запрет окончания задачи раньше начала;
- запрет зависимостей между разными проектами;
- обнаружение циклических зависимостей;
- очистка входящих и исходящих зависимостей при удалении задачи.

Данные пользователя не мигрируются и не переписываются при запуске тестов: каждый сценарий использует отдельную временную папку.
