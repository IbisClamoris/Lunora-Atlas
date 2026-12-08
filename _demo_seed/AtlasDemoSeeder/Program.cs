using Lunora.Dayline.Core;
using TaskStatus = Lunora.Dayline.Core.TaskStatus;
using System.Text.Json;

var data = @"C:\Users\vipma\AppData\Local\Lunora\Dayline";
var assets = @"C:\ProgramData\SentinelX\workspace\Lunora.Dayline\_demo_seed\assets";
var projects = new ProjectStore(Path.Combine(data, "projects.json"));
var tasks = new TaskStore(Path.Combine(data, "tasks.json"));
var stages = new ProjectStageStore(Path.Combine(data, "ProjectStages"));
var refs = new ProjectReferenceStore(Path.Combine(data, "References"));
var canvas = new CanvasStore(Path.Combine(data, "Canvas"));
var links = new CanvasConnectionStore(Path.Combine(data, "CanvasConnections"));
var snapshots = new CanvasSnapshotStore(Path.Combine(data, "CanvasSnapshots"));

var existing = (await projects.GetAllAsync()).FirstOrDefault(p => p.Name == "Lunora Atlas · Демонстрационный проект");
if (existing is not null) throw new Exception("Demo project already exists; refusing to duplicate.");
var project = await projects.CreateAsync(new CreateProjectRequest(
    "Lunora Atlas · Демонстрационный проект",
    "Тестовый проект для проверки полного цикла: этапы, задачи, референсы, визуальное полотно, связи и снимки. Все данные демонстрационные."));
var pid = project.Id;

var stageSpecs = new[] {
    ("Исследование и концепция","Сценарии использования, аудит возможностей и границы проекта.", "2026-12-07","2026-12-11","Completed"),
    ("Архитектура и структура","Модель данных, связи сущностей и карта экранов.", "2026-12-12","2026-12-19","Active"),
    ("Визуальная система","Цвета, компоненты, сетка и визуальные референсы.", "2026-12-20","2026-12-29","Active"),
    ("Реализация","Этапы, задачи, библиотека материалов и интерактивное полотно.", "2026-12-30","2027-01-12","Planned"),
    ("Тестирование и выпуск","Проверка сценариев, исправления и подготовка релиза.", "2027-01-13","2027-01-20","Planned")
};
var stageRows = new List<ProjectStage>();
foreach (var s in stageSpecs)
    stageRows.Add(await stages.CreateAsync(new CreateProjectStageRequest(pid,s.Item1,s.Item2,DateOnly.Parse(s.Item3),DateOnly.Parse(s.Item4),s.Item5)));

var taskSpecs = new[] {
    ("Собрать ключевые пользовательские сценарии","Описать основные ежедневные сценарии работы с проектом.", "2026-12-08",TaskPriority.High,TaskStatus.Completed,90),
    ("Составить карту сущностей","Проект, этап, задача, референс, узел и связь полотна.", "2026-12-13",TaskPriority.High,TaskStatus.Completed,120),
    ("Проверить структуру этапов","Проверить даты, статусы и порядок этапов.", "2026-12-16",TaskPriority.Normal,TaskStatus.InProgress,60),
    ("Подготовить визуальные референсы","Собрать направление интерфейса и карточек.", "2026-12-22",TaskPriority.High,TaskStatus.InProgress,90),
    ("Связать заметки полотна с задачами","Проверить переход от визуальной идеи к исполняемой задаче.", "2027-01-04",TaskPriority.Normal,TaskStatus.Planned,75),
    ("Проверить библиотеку вложений","Открытие, категории, заметки и отображение файлов.", "2027-01-08",TaskPriority.Normal,TaskStatus.Planned,60),
    ("Провести регрессионную проверку","Убедиться, что новые функции не затронули существующие.", "2027-01-16",TaskPriority.Urgent,TaskStatus.Inbox,120),
    ("Подготовить демонстрационный релиз","Собрать итоговый сценарий и список известных ограничений.", "2027-01-19",TaskPriority.Low,TaskStatus.Inbox,90)
};
var taskRows = new List<DaylineTask>();
foreach (var t in taskSpecs) {
    var created = await tasks.CreateAsync(new CreateTaskRequest(t.Item1,t.Item2,
        new DateTimeOffset(DateOnly.Parse(t.Item3).ToDateTime(new TimeOnly(17,0)), TimeSpan.FromHours(6)),
        t.Item6,t.Item4,project.Name));
    var updated = await tasks.UpdateAsync(created.Id,new UpdateTaskRequest(Status:t.Item5));
    taskRows.Add(updated!);
}

var brief = await refs.AddAsync(new AddProjectReferenceRequest(pid,Path.Combine(assets,"project-brief.md"),"Документ","Краткое описание демонстрационного проекта."));
var visual = await refs.AddAsync(new AddProjectReferenceRequest(pid,Path.Combine(assets,"visual-direction.md"),"Дизайн","Палитра и визуальные принципы Lunora Moonlight."));
var layout = await refs.AddAsync(new AddProjectReferenceRequest(pid,Path.Combine(assets,"atlas-layout-reference.svg"),"Изображение","Схематичный референс структуры рабочего пространства."));

var nodes = new List<AtlasCanvasNode>();
var group = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"group","Продуктовая концепция","Основной контур демонстрационного проекта.",X:80,Y:70));
nodes.Add(group);
var n1 = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"note","Цель проекта","Проверить связность всех инструментов Atlas на одном проекте.",X:130,Y:170)); nodes.Add(n1);
var n2 = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"note","Этапы","Исследование → архитектура → дизайн → реализация → выпуск.",X:480,Y:170)); nodes.Add(n2);
var n3 = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"note","Задачи","Задачи распределены по статусам и имеют сроки и приоритеты.",X:850,Y:170)); nodes.Add(n3);
var n4 = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"reference",brief.FileName,brief.Category,brief.Id,X:130,Y:440)); nodes.Add(n4);
var n5 = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"reference",visual.FileName,visual.Category,visual.Id,X:480,Y:440)); nodes.Add(n5);
var n6 = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"reference",layout.FileName,layout.Category,layout.Id,X:850,Y:440)); nodes.Add(n6);
var n7 = await canvas.CreateAsync(new CreateCanvasNodeRequest(pid,"note","Критерии готовности","Все разделы наполнены; связи открываются; изменения сохраняются после перезапуска.",X:480,Y:700)); nodes.Add(n7);
foreach (var n in new[]{n1,n2,n3,n4,n5,n6,n7})
    await canvas.UpdateAsync(pid,n.Id,new UpdateCanvasNodeRequest(GroupId:group.Id,SetGroup:true));
await canvas.UpdateAsync(pid,n1.Id,new UpdateCanvasNodeRequest(TaskId:taskRows[0].Id,SetTask:true));
await canvas.UpdateAsync(pid,n2.Id,new UpdateCanvasNodeRequest(TaskId:taskRows[1].Id,SetTask:true));
await canvas.UpdateAsync(pid,n3.Id,new UpdateCanvasNodeRequest(TaskId:taskRows[6].Id,SetTask:true));
await canvas.UpdateAsync(pid,n4.Id,new UpdateCanvasNodeRequest(TaskId:taskRows[3].Id,SetTask:true));
var connections = new[] {
    (group.Id,n1.Id,"цель"),(n1.Id,n2.Id,"определяет структуру"),(n2.Id,n3.Id,"декомпозируется в"),
    (n2.Id,n4.Id,"описание"),(n2.Id,n5.Id,"визуальный язык"),(n5.Id,n6.Id,"пример компоновки"),
    (n3.Id,n7.Id,"проверяется через"),(n4.Id,n7.Id,"критерии")
};
foreach(var c in connections) await links.CreateAsync(new CreateCanvasConnectionRequest(pid,c.Item1,c.Item2,c.Item3));
var snapshot = await snapshots.CreateAsync(pid,"Исходная демонстрационная схема",await canvas.GetForProjectAsync(pid),await links.GetForProjectAsync(pid));
var result = new {
  project,
  stages=stageRows.Select(s=>new{name=s.Name,status=s.Status,startsOn=s.StartsOn,endsOn=s.EndsOn}),
  tasks=taskRows.Select(t=>new{title=t.Title,status=t.Status.ToString(),priority=t.Priority.ToString(),dueAt=t.DueAt}),
  references=new[]{brief,visual,layout}.Select(r=>new{r.Id,r.FileName,r.Category,r.SizeBytes}),
  canvasNodes=(await canvas.GetForProjectAsync(pid)).Count,
  canvasConnections=(await links.GetForProjectAsync(pid)).Count,
  snapshot=snapshot.Name,
  dataDirectory=data
};
Console.WriteLine(JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
