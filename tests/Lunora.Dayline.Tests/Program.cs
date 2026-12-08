using Lunora.Dayline.Core;

var tests = new (string Name, Func<Task> Run)[]
{
    ("Task creation persists optional scheduling fields", TaskCreationPersists),
    ("Task update rejects end before start", TaskDateValidation),
    ("Task due-date batches apply atomically", DueDateBatchAtomic),
    ("Dependencies reject cross-project links", CrossProjectDependencyRejected),
    ("Dependencies reject cycles", DependencyCycleRejected),
    ("Deleting a task removes incoming and outgoing dependencies", DeleteTaskDependencies),
    ("Assistant provider selection falls back to Basic", AssistantProviderFallback),
    ("Assistant proposals require allowed capabilities", AssistantCapabilityValidation),
    ("Assistant mutations require confirmation", AssistantConfirmationPolicy),
    ("Assistant answers project-specific questions", AssistantProjectContext),
    ("Assistant summarizes urgent workload", AssistantWorkloadContext),
    ("Assistant explains its actual capabilities", AssistantCapabilitiesAnswer),
    ("Local provider lists installed models", OllamaListsModels),
    ("Local provider sends contextual chat request", OllamaChatRequest),
    ("Local provider streams response chunks", OllamaStreamingResponse),
    ("Atlas profile enforces concise natural responses", AtlasProfileRules),
    ("Atlas profile includes task and reference context", AtlasOperationalContext),
    ("Atlas analyst identifies deadline and workload risks", AtlasAnalystRisks),
    ("Conversation memory persists recent turns", ConversationMemoryPersists),
    ("Atlas stores independent project conversations", AtlasConversationStorePersists),
    ("Atlas preserves long source messages for recall", AtlasLongConversationSourcePersists),
    ("Project planner respects dependencies, stages and deadlines", ProjectPlannerOrder),
    ("Project scenario forecasts estimates and exposes missing data", ProjectScenarioForecast),
    ("Project scenario starts on the next workday when requested on a weekend", ProjectScenarioWeekendStart),
    ("Project scenarios compare baseline, accelerated and limited availability", ProjectScenarioComparisonWorks),
    ("Project audit detects missing stages and schedule conflicts", ProjectAuditFindsIssues),
    ("Canvas nodes, connections and snapshots persist independently", CanvasWorkspacePersists),
    ("Backup restore verifies archives and preserves current data", BackupRestoreIsSafe),
    ("Google Calendar import is idempotent and removes cancelled events", GoogleCalendarImportIsIdempotent),
    ("Google Calendar export attaches remote IDs and avoids duplicate creation", GoogleCalendarExportIsIdempotent),
    ("Google Calendar API failures are surfaced without corrupting local data", GoogleCalendarApiFailureIsSafe)
};
var failed = 0;
foreach (var test in tests)
{
    try { await test.Run(); Console.WriteLine($"PASS  {test.Name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL  {test.Name}: {ex.Message}"); }
}
Console.WriteLine($"{tests.Length - failed}/{tests.Length} checks passed.");
return failed == 0 ? 0 : 1;

static string Temp() { var p = Path.Combine(Path.GetTempPath(), "LunoraAtlasTests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(p); return p; }
static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

static async Task TaskCreationPersists()
{
    var dir = Temp(); var store = new TaskStore(Path.Combine(dir, "tasks.json"));
    var start = DateTimeOffset.Parse("2026-12-10T09:00:00+06:00");
    var end = DateTimeOffset.Parse("2026-12-10T17:00:00+06:00");
    var task = await store.CreateAsync(new CreateTaskRequest("Test", Project: "Demo", StartsAt: start, EndsAt: end, EstimateMinutes: 60));
    var loaded = (await store.GetAllAsync()).Single();
    Assert(loaded.Id == task.Id && loaded.StartsAt == start && loaded.EndsAt == end && loaded.Project == "Demo", "Persisted task fields differ.");
}
static async Task DueDateBatchAtomic()
{
    var dir = Temp(); var store = new TaskStore(Path.Combine(dir, "tasks.json"));
    var originalA = DateTimeOffset.Parse("2026-12-10T09:00:00+06:00");
    var originalB = DateTimeOffset.Parse("2026-12-11T09:00:00+06:00");
    var a = await store.CreateAsync(new CreateTaskRequest("Batch A", DueAt: originalA));
    var b = await store.CreateAsync(new CreateTaskRequest("Batch B", DueAt: originalB));
    var nextA = originalA.AddDays(1); var nextB = originalB.AddDays(1);
    var stale = await store.TryUpdateDueDatesAsync([new DueDateChange(a.Id, originalA, nextA), new DueDateChange(b.Id, originalB.AddMinutes(1), nextB)]);
    var unchanged = await store.GetAllAsync();
    Assert(!stale && unchanged.Single(x => x.Id == a.Id).DueAt == originalA && unchanged.Single(x => x.Id == b.Id).DueAt == originalB, "Stale batch partially changed task dates.");
    var applied = await store.TryUpdateDueDatesAsync([new DueDateChange(a.Id, originalA, nextA), new DueDateChange(b.Id, originalB, nextB)]);
    var changed = await store.GetAllAsync();
    Assert(applied && changed.Single(x => x.Id == a.Id).DueAt == nextA && changed.Single(x => x.Id == b.Id).DueAt == nextB, "Valid batch did not update all task dates.");
    var duplicateRejected = false;
    try { await store.TryUpdateDueDatesAsync([new DueDateChange(a.Id, nextA, originalA), new DueDateChange(a.Id, nextA, originalA)]); } catch (ArgumentException) { duplicateRejected = true; }
    Assert(duplicateRejected, "Duplicate task IDs were accepted in a batch.");
}
static async Task TaskDateValidation()
{
    var dir = Temp(); var store = new TaskStore(Path.Combine(dir, "tasks.json"));
    var task = await store.CreateAsync(new CreateTaskRequest("Date test"));
    var rejected = false;
    try { await store.UpdateAsync(task.Id, new UpdateTaskRequest(StartsAt: DateTimeOffset.Parse("2026-12-12T10:00:00+06:00"), EndsAt: DateTimeOffset.Parse("2026-12-11T10:00:00+06:00"))); }
    catch (ArgumentException) { rejected = true; }
    Assert(rejected, "Invalid date range was accepted.");
}
static async Task CrossProjectDependencyRejected()
{
    var dir = Temp(); var store = new TaskStore(Path.Combine(dir, "tasks.json")); var deps = new TaskDependencyStore(Path.Combine(dir, "deps.json"));
    var a = await store.CreateAsync(new CreateTaskRequest("A", Project: "P1"));
    var b = await store.CreateAsync(new CreateTaskRequest("B", Project: "P2"));
    var rejected = false;
    try { await deps.SetPrerequisitesAsync(a.Id, [b.Id], await store.GetAllAsync()); } catch (ArgumentException) { rejected = true; }
    Assert(rejected, "Cross-project dependency was accepted.");
}
static async Task DependencyCycleRejected()
{
    var dir = Temp(); var store = new TaskStore(Path.Combine(dir, "tasks.json")); var deps = new TaskDependencyStore(Path.Combine(dir, "deps.json"));
    var a = await store.CreateAsync(new CreateTaskRequest("A", Project: "P"));
    var b = await store.CreateAsync(new CreateTaskRequest("B", Project: "P"));
    var all = await store.GetAllAsync();
    await deps.SetPrerequisitesAsync(a.Id, [b.Id], all);
    var rejected = false;
    try { await deps.SetPrerequisitesAsync(b.Id, [a.Id], all); } catch (ArgumentException) { rejected = true; }
    Assert(rejected, "Cyclic dependency was accepted.");
}
static async Task DeleteTaskDependencies()
{
    var dir = Temp(); var store = new TaskStore(Path.Combine(dir, "tasks.json")); var deps = new TaskDependencyStore(Path.Combine(dir, "deps.json"));
    var a = await store.CreateAsync(new CreateTaskRequest("A", Project: "P"));
    var b = await store.CreateAsync(new CreateTaskRequest("B", Project: "P"));
    var c = await store.CreateAsync(new CreateTaskRequest("C", Project: "P"));
    var all = await store.GetAllAsync();
    await deps.SetPrerequisitesAsync(b.Id, [a.Id], all);
    await deps.SetPrerequisitesAsync(c.Id, [b.Id], all);
    var removed = await deps.DeleteForTaskAsync(b.Id);
    Assert(removed == 2 && (await deps.GetAllAsync()).Count == 0, "Dependent links were not fully removed.");
}

static Task AssistantProviderFallback()
{
    var basic = new TestAssistantProvider(AssistantProviderKind.Basic, true);
    var local = new TestAssistantProvider(AssistantProviderKind.Local, false);
    Assert(ReferenceEquals(AssistantProviderSelection.Select(AssistantProviderKind.Local, [local, basic]), basic), "Unavailable local provider did not fall back to Basic.");
    return Task.CompletedTask;
}
static Task AssistantCapabilityValidation()
{
    var proposal = new AssistantProposal(AssistantIntentKind.CreateTask, "Create task", Title: "Prepare release");
    Assert(!AssistantProposalPolicy.IsAllowed(proposal, AssistantCapability.ReadTasks), "Create-task proposal bypassed capability restrictions.");
    Assert(AssistantProposalPolicy.IsAllowed(proposal, AssistantCapability.CreateTask), "Allowed create-task proposal was rejected.");
    Assert(!AssistantProposalPolicy.IsAllowed(new AssistantProposal(AssistantIntentKind.CreateTask, "Missing title"), AssistantCapability.CreateTask), "Empty task title was accepted.");
    return Task.CompletedTask;
}
static Task AssistantConfirmationPolicy()
{
    Assert(AssistantProposalPolicy.MustConfirm(new AssistantProposal(AssistantIntentKind.CompleteTask, "Complete task", TargetId: "task-1")), "Completion did not require confirmation.");
    Assert(!AssistantProposalPolicy.MustConfirm(new AssistantProposal(AssistantIntentKind.AnswerQuestion, "Answer")), "Read-only answer incorrectly required confirmation.");
    return Task.CompletedTask;
}

static Task AssistantProjectContext()
{
    var project = new AtlasProject(Guid.NewGuid(), "Lunora Atlas", "Project management app", "Active", DateTimeOffset.Now, DateTimeOffset.Now);
    var tasks = new DaylineTask[]
    {
        new(Guid.NewGuid(), "Fix calendar sync", null, DateTimeOffset.Now.AddDays(-1), 45, TaskPriority.Urgent, Lunora.Dayline.Core.TaskStatus.Inbox, "Lunora Atlas", DateTimeOffset.Now, DateTimeOffset.Now),
        new(Guid.NewGuid(), "Polish dashboard", null, null, 30, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Completed, "Lunora Atlas", DateTimeOffset.Now, DateTimeOffset.Now),
        new(Guid.NewGuid(), "Other task", null, null, 20, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Inbox, "Other", DateTimeOffset.Now, DateTimeOffset.Now)
    };
    var answer = AssistantContextResponder.TryRespond("Что по проекту Lunora Atlas?", tasks, [project], DateTimeOffset.Now)!;
    Assert(answer.Contains("1 активных, 1 завершено, 1 просрочено"), "Project summary did not aggregate its own tasks.");
    Assert(answer.Contains("Fix calendar sync"), "Project summary omitted urgent work.");
    Assert(!answer.Contains("Other task"), "Project summary leaked tasks from another project.");
    return Task.CompletedTask;
}
static Task AssistantWorkloadContext()
{
    var project = new AtlasProject(Guid.NewGuid(), "Demo", null, "Active", DateTimeOffset.Now, DateTimeOffset.Now);
    var tasks = new DaylineTask[]
    {
        new(Guid.NewGuid(), "A", null, null, 60, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Inbox, "Demo", DateTimeOffset.Now, DateTimeOffset.Now),
        new(Guid.NewGuid(), "B", null, null, 30, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Completed, "Demo", DateTimeOffset.Now, DateTimeOffset.Now)
    };
    var answer = AssistantContextResponder.TryRespond("Какая у меня загруженность?", tasks, [project], DateTimeOffset.Now)!;
    Assert(answer.Contains("1 активных задач") && answer.Contains("1 ч 0 мин"), "Workload summary returned incorrect totals.");
    return Task.CompletedTask;
}

static Task AssistantCapabilitiesAnswer()
{
    var answer = AssistantContextResponder.TryRespond("Привет, что ты умеешь?", [], [], DateTimeOffset.Now)!;
    Assert(answer.StartsWith("Я Атлас"), "Assistant did not identify itself as Atlas.");
    Assert(answer.Contains("создавать задачу") && answer.Contains("Перепланировать день"), "Supported actions were not explained.");
    Assert(answer.Contains("пока не редактирую структуру проектов"), "Unsupported capabilities were not disclosed.");
    Assert(!answer.Contains("демонстрационный проект"), "Capability answer was incorrectly derived from project data.");
    return Task.CompletedTask;
}
static Task AtlasProfileRules()
{
    var prompt = AtlasAssistantProfile.BuildSystemPrompt(new AssistantRequest("Какие проекты?", DateTimeOffset.Now, AssistantCapability.ReadProjects,
        Projects: [new AssistantProjectContext("Lunora Atlas", "Демонстрационный проект", "Active")]));
    Assert(prompt.Contains("Не пересказывай вопрос") && prompt.Contains("НИКОГДА не показывай внутренние рассуждения"), "Concise response and hidden reasoning rules are missing.");
    Assert(prompt.Contains("Пользователь: Какие у меня проекты?") && prompt.Contains("Lunora Atlas"), "Few-shot examples or project context are missing.");
    return Task.CompletedTask;
}
static Task AtlasOperationalContext()
{
    var request = new AssistantRequest("Что по проекту?", DateTimeOffset.Now, AssistantCapability.ReadProjects | AssistantCapability.ReadTasks,
        Tasks: [new AssistantTaskContext("t1", "Подготовить релиз", "Atlas", "InProgress", "High", null, 90, "Проверить сборку", null, null, "Мари", 35, "Подготовка", "s1")],
        Projects: [new AssistantProjectContext("Atlas", "Project app", "Active")],
        Stages: [new AssistantStageContext("Atlas", "Подготовка", "Сборка и тестирование", "InProgress", null, null, "s1")],
        Dependencies: [new AssistantDependencyContext("Подготовить релиз", "Проверить сборку")],
        References: [new AssistantReferenceContext("Atlas", "release-notes.md", "Document", "Черновик релизных заметок", "Подготовить релиз")]);
    var prompt = AtlasAssistantProfile.BuildSystemPrompt(request);
    Assert(prompt.Contains("Подготовить релиз") && prompt.Contains("Проверить сборку") && prompt.Contains("Мари"), "Task metadata was omitted from assistant context.");
    Assert(prompt.Contains("Подготовка") && prompt.Contains("release-notes.md") && prompt.Contains("Черновик релизных заметок"), "Stage or reference context was omitted.");
    Assert(prompt.Contains("ПОЛНОТА ПЕРЕСКАЗА ИЗ ИСТОРИИ") && prompt.Contains("Сохраняй исходный порядок"), "History completeness instructions are missing.");
Assert(prompt.Contains("ПРОВЕРЕННАЯ СВОДКА") && prompt.Contains("трудоёмкость — разные величины") && prompt.Contains("завершённых и отменённых"), "Grounded calculation rules and deterministic task aggregates are missing.");
    return Task.CompletedTask;
}
static Task AtlasAnalystRisks()
{
    var now = DateTimeOffset.Parse("2026-12-10T12:00:00+06:00");
    var request = new AssistantRequest("Покажи риски сроков и нагрузку", now, AssistantCapability.ReadProjects | AssistantCapability.ReadTasks,
        Tasks: [
            new AssistantTaskContext("1", "Просроченный релиз", "Atlas", "InProgress", "Urgent", now.AddDays(-2), 180),
            new AssistantTaskContext("2", "Новая важная задача", "Atlas", "Planned", "High", null, null),
            new AssistantTaskContext("3", "Обычная задача", "Other", "Planned", "Normal", now.AddDays(3), 60),
            new AssistantTaskContext("4", "Готово", "Atlas", "Completed", "Urgent", now.AddDays(-1), 30)],
        Stages: [new AssistantStageContext("Atlas", "Релиз", null, "Active", null, DateOnly.FromDateTime(now.AddDays(-1).DateTime))],
        Dependencies: [new AssistantDependencyContext("Новая важная задача", "Просроченный релиз"), new AssistantDependencyContext("Новая важная задача", "Готово")]);
    var result = AtlasProjectAnalyst.TryAnalyze(request) ?? "";
    Assert(result.Contains("Просроченные задачи: 1") && result.Contains("без срока: 1"), "Deadline risks were not calculated correctly.");
    Assert(result.Contains("Этапов с прошедшей датой") && result.Contains("зависит от"), "Stage or dependency risks were omitted.");
    Assert(result.Contains("Активных задач: 3"), "Completed tasks were included in workload.");
    Assert(result.Contains("без оценки: 1") && !result.Contains("условно принято 30"), "Missing estimates were replaced with invented workload.");
    Assert(result.Contains("Незавершённых зависимостей между активными задачами: 1") && !result.Contains("зависит от «Готово»"), "Completed prerequisite was reported as an active blocker.");
    Assert(result.Contains("Самая длинная цепочка влияния") && result.Contains("Просроченный релиз → Новая важная задача"), "Dependency impact chain was not explained.");
    Assert(result.Contains("Ключевая точка влияния: «Просроченный релиз»") && result.Contains("Первым делом проверь фактический статус") && result.Contains("Уверенность высокая в самой структуре цепочки"), "Dependency impact recommendation or confidence was omitted.");
    Assert(AtlasProjectAnalyst.TryAnalyze(request with { Message = "Привет" }) is null, "Analyst intercepted an unrelated message.");
    return Task.CompletedTask;
}
static Task ProjectAuditFindsIssues()
{
    var now = DateTimeOffset.Parse("2026-12-11T12:00:00+06:00");
    var projectId = Guid.NewGuid(); var stageId = Guid.NewGuid();
    var stage = new ProjectStage(stageId, projectId, "Design", null, new DateOnly(2026, 12, 12), new DateOnly(2026, 12, 19), "Active", 0, now, now);
    var misplaced = new DaylineTask(Guid.NewGuid(), "Late task", null, now.AddDays(12), 60, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Inbox, "Demo", now, now, stageId);
    var missingStage = new DaylineTask(Guid.NewGuid(), "Unassigned", null, null, 30, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Inbox, "Demo", now, now);
    var overdue = new DaylineTask(Guid.NewGuid(), "Overdue", null, now.AddDays(-1), 30, TaskPriority.High, Lunora.Dayline.Core.TaskStatus.Planned, "Demo", now, now, stageId);
    var prerequisite = new DaylineTask(Guid.NewGuid(), "Prerequisite", null, now.AddDays(5), 30, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.InProgress, "Demo", now, now, stageId);
    var dependent = new DaylineTask(Guid.NewGuid(), "Dependent", null, now.AddDays(2), 30, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Inbox, "Demo", now, now, stageId);
    var done = new DaylineTask(Guid.NewGuid(), "Completed prerequisite", null, now.AddDays(8), 30, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Completed, "Demo", now, now, stageId);
    var deps = new[] { new TaskDependency(Guid.NewGuid(), dependent.Id, prerequisite.Id, now), new TaskDependency(Guid.NewGuid(), misplaced.Id, done.Id, now) };
    var issues = AtlasProjectPlanner.Audit("Demo", [misplaced, missingStage, prerequisite, dependent, done, overdue], [stage], deps, now);
    Assert(issues.Any(x => x.Contains("выходит за конец этапа")), "Stage end conflict was not detected.");
    Assert(issues.Any(x => x.Contains("не привязана к этапу")), "Task without stage was not detected.");
    Assert(issues.Any(x => x.Contains("Overdue") && x.Contains("просрочена")), "Overdue task was not detected.");
    Assert(issues.Any(x => x.Contains("раньше срока предварительной задачи")), "Dependency date conflict was not detected.");
    Assert(!issues.Any(x => x.Contains("Completed prerequisite")), "Completed prerequisite was incorrectly treated as a blocker.");
    return Task.CompletedTask;
}
static Task ProjectScenarioForecast()
{
    var now = DateTimeOffset.Parse("2026-12-07T08:00:00+06:00");
    var projectId = Guid.NewGuid(); var stageId = Guid.NewGuid();
    var stage = new ProjectStage(stageId, projectId, "Подготовка", null, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 11), "Active", 0, now, now);
    var first = new DaylineTask(Guid.NewGuid(), "Исследование", null, null, 120, TaskPriority.High, Lunora.Dayline.Core.TaskStatus.InProgress, "Scenario", now, now, stageId);
    var second = new DaylineTask(Guid.NewGuid(), "Реализация", null, null, 180, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Planned, "Scenario", now, now, stageId);
    var third = new DaylineTask(Guid.NewGuid(), "Проверка", null, null, null, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Planned, "Scenario", now, now, stageId);
    var edge = new TaskDependency(Guid.NewGuid(), second.Id, first.Id, now);
    var result = AtlasProjectPlanner.BuildScenario("Scenario", [first, second, third], [stage], [edge], now, new TimeOnly(9,0), new TimeOnly(17,0));
    Assert(result.ActiveTasks == 3 && result.TotalEstimatedMinutes == 300 && result.MissingEstimates == 1, "Scenario totals or missing estimates are incorrect.");
    Assert(!result.IsForecastComplete && result.ForecastFinish is null, "Scenario claimed an exact finish with missing estimates.");
    Assert(result.Tasks.Single(x => x.TaskId == first.Id).IsCritical && result.Tasks.Single(x => x.TaskId == second.Id).IsCritical, "Critical dependency chain was not identified.");
    Assert(result.Tasks.Single(x => x.TaskId == third.Id).PlannedFinish is null, "Task without estimate was assigned a fabricated schedule.");
    return Task.CompletedTask;
}
static Task ProjectScenarioComparisonWorks()
{
    var now = DateTimeOffset.Parse("2026-12-07T08:00:00+06:00");
    var stageId = Guid.NewGuid(); var projectId = Guid.NewGuid();
    var stage = new ProjectStage(stageId, projectId, "Work", null, null, null, "Active", 0, now, now);
    var task = new DaylineTask(Guid.NewGuid(), "Long task", null, null, 3000, TaskPriority.Normal,
        Lunora.Dayline.Core.TaskStatus.Planned, "Compare", now, now, stageId);
    var result = AtlasProjectPlanner.CompareScenarios("Compare", [task], [stage], [], now, new TimeOnly(9,0), new TimeOnly(18,0));
    Assert(result.Baseline.ForecastFinish is not null && result.Accelerated.ForecastFinish is not null && result.LimitedAvailability.ForecastFinish is not null, "All complete scenarios should have forecasts.");
    Assert(result.Accelerated.WorkdayEnd > result.Baseline.WorkdayEnd, "Accelerated scenario did not extend daily availability.");
    Assert(result.LimitedAvailability.WorkdayEnd < result.Baseline.WorkdayEnd, "Limited scenario did not reduce daily availability.");
    Assert(result.Accelerated.ForecastFinish < result.Baseline.ForecastFinish && result.Baseline.ForecastFinish < result.LimitedAvailability.ForecastFinish, "Scenario forecasts are not ordered by availability.");
    Assert(task.EstimateMinutes == 3000 && task.DueAt is null, "Scenario comparison modified source task data.");
    return Task.CompletedTask;
}
static Task ProjectScenarioWeekendStart()
{
    var saturday = DateTimeOffset.Parse("2026-12-12T10:00:00+06:00");
    var stageId = Guid.NewGuid(); var projectId = Guid.NewGuid();
    var stage = new ProjectStage(stageId, projectId, "Work", null, null, null, "Active", 0, saturday, saturday);
    var task = new DaylineTask(Guid.NewGuid(), "Weekend task", null, null, 60, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.Planned, "Weekend", saturday, saturday, stageId);
    var result = AtlasProjectPlanner.BuildScenario("Weekend", [task], [stage], [], saturday, new TimeOnly(9,0), new TimeOnly(17,0));
    var start = result.Tasks.Single().PlannedStart ?? throw new Exception("Task start was not forecast.");
    Assert(start.DayOfWeek == DayOfWeek.Monday && start.Hour == 9, "Weekend forecast did not move to Monday workday start.");
    return Task.CompletedTask;
}

static Task ProjectPlannerOrder()
{
    var now = DateTimeOffset.Parse("2026-12-11T12:00:00+06:00");
    var stageA = new ProjectStage(Guid.NewGuid(), Guid.NewGuid(), "Foundation", null, null, null, "Active", 0, now, now);
    var stageB = new ProjectStage(Guid.NewGuid(), stageA.ProjectId, "Release", null, null, null, "Planned", 1, now, now);
    var a = new DaylineTask(Guid.NewGuid(), "Foundation task", null, now.AddDays(-1), 60, TaskPriority.Normal, Lunora.Dayline.Core.TaskStatus.InProgress, "Demo", now, now, stageA.Id);
    var b = new DaylineTask(Guid.NewGuid(), "Release task", null, now.AddDays(2), 60, TaskPriority.Urgent, Lunora.Dayline.Core.TaskStatus.Inbox, "Demo", now, now, stageB.Id);
    var done = new DaylineTask(Guid.NewGuid(), "Done", null, null, 30, TaskPriority.Urgent, Lunora.Dayline.Core.TaskStatus.Completed, "Demo", now, now);
    var plan = AtlasProjectPlanner.Build("Demo", [a, b, done], [stageA, stageB], [new TaskDependency(Guid.NewGuid(), b.Id, a.Id, now)], now);
    Assert(plan.Count == 2 && plan[0].Task.Id == a.Id && plan[1].Task.Id == b.Id, "Planner ignored stage or dependency ordering.");
    var suggested = plan[0].SuggestedDueAt ?? throw new Exception("Overdue task has no proposed date.");
    Assert(suggested.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday, "Overdue task was not moved to a proposed working day.");
    Assert(plan[1].BlockedBy == "Foundation task", "Open prerequisite was not identified as a blocker.");
    return Task.CompletedTask;
}
static async Task AtlasConversationStorePersists()
{
    var path = Path.Combine(Temp(), "conversations.json"); var store = new AtlasConversationStore(path); var projectId = Guid.NewGuid(); var first = await store.CreateAsync(projectId, "Atlas");
    await store.AppendExchangeAsync(first.Id, "Покажи риски", "Есть две задачи без сроков."); await store.RenameAsync(first.Id, "Риски проекта"); var second = await store.CreateAsync(null, null);
    var reloaded = new AtlasConversationStore(path); var items = await reloaded.GetAllAsync();
    Assert(items.Count == 2 && items.Single(x => x.Id == first.Id).Title == "Риски проекта", "Conversation metadata did not persist.");
    Assert(items.Single(x => x.Id == first.Id).ProjectId == projectId && items.Single(x => x.Id == first.Id).Turns.Count == 2, "Project scope or turns did not persist.");
    await reloaded.DeleteAsync(second.Id); Assert((await reloaded.GetAllAsync()).Count == 1, "Conversation deletion failed.");
}
static async Task AtlasLongConversationSourcePersists()
{
    var path = Path.Combine(Temp(), "long-conversations.json");
    var store = new AtlasConversationStore(path);
    var conversation = await store.CreateAsync(null, null);
    var source = "Исходный план проекта\n" + string.Join("\n", Enumerable.Range(1, 180).Select(i => $"{i}. Этап {i}: выполнить важную задачу и проверить результат.")) + "\nУНИКАЛЬНЫЙ_ПОСЛЕДНИЙ_ПУНКТ";
    await store.AppendExchangeAsync(conversation.Id, source, "План принят.");
    var reloaded = new AtlasConversationStore(path);
    var saved = (await reloaded.GetAsync(conversation.Id))!.Turns[0].Content;
    Assert(saved.Length > 1600 && saved.Contains("УНИКАЛЬНЫЙ_ПОСЛЕДНИЙ_ПУНКТ"), "Long original user source was truncated before persistence.");
}

static async Task ConversationMemoryPersists()
{
    var path = Path.Combine(Temp(), "conversation.json");
    var memory = new AtlasConversationMemory(path);
    await memory.AppendExchangeAsync("Какие проекты?", "Один проект: Atlas.");
    var reloaded = new AtlasConversationMemory(path);
    var history = await reloaded.GetRecentAsync();
    Assert(history.Count == 2 && history[0].Role == "user" && history[1].Content.Contains("Atlas"), "Recent conversation was not persisted in order.");
    await reloaded.ClearAsync();
    Assert((await reloaded.GetRecentAsync()).Count == 0, "Conversation clear did not empty memory.");
}
static async Task OllamaListsModels()
{
    var handler = new FakeHttpHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"models\":[{\"name\":\"qwen3:4b-instruct\"},{\"name\":\"llama3.2:3b\"}]}") });
    var provider = new OllamaAssistantProvider(new HttpClient(handler), enabled: true);
    var models = await provider.GetInstalledModelsAsync();
    Assert(models.Count == 2 && await provider.CheckAvailabilityAsync(), "Ollama model discovery failed.");
}

static async Task OllamaChatRequest()
{
    string? posted = null;
    var handler = new FakeHttpHandler(req =>
    {
        if (req.Method == HttpMethod.Get)
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"models\":[{\"name\":\"qwen3:4b-instruct\"}]}") };
        posted = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"message\":{\"content\":\"По проекту есть две активные задачи.\"}}") };
    });
    var provider = new OllamaAssistantProvider(new HttpClient(handler), enabled: true);
    var answer = await provider.RespondAsync(new AssistantRequest("Сделай краткую сводку", DateTimeOffset.Now, AssistantCapability.ReadProjects | AssistantCapability.ReadTasks,
        [new AssistantTaskContext("1", "Подготовить релиз", "Atlas", "Inbox", "High", null, 60)],
        [new AssistantProjectContext("Atlas", "Project app", "Active")]));
    Assert(answer.Handled && answer.Message.Contains("две активные"), "Local model response was not returned.");
    Assert(posted is not null && posted.Contains("Atlas") && posted.Contains("qwen3:4b-instruct"), "Context was not sent to the local model.");
    var originalPlan = "План проекта: REGRESSION_CHECK_MARKER.\n1. Исследование и концепция (07.12.2026 – 11.12.2026):\n   — Собрать ключевые пользовательские сценарии (выполнено).\n2. Архитектура и структура (12.12.2026 – 19.12.2026):\n   — Составить карту сущностей (выполнено).\n   — Проверить структуру этапов (в работе).\n3. Визуальная система (20.12.2026 – 29.12.2026):\n   — Подготовить визуальные референсы (в работе).\n4. Реализация (30.12.2026 – 12.01.2027):\n   — Связать заметки полотна с задачами (планируется).\n   — Проверить библиотеку вложений (планируется).\n5. Тестирование и выпуск (13.01.2027 – 20.01.2027):\n   — Провести регрессионную проверку (планируется).\n   — Подготовить демонстрационный релиз (планируется).";
    var wrongSummary = new AssistantConversationTurn("assistant", "План проекта: 1. Исследование. 2. Архитектура. 3. Визуальная система. 4. Реализация. 5. Тестирование и выпуск — Подготовить демонстрационный релиз.");
    var historyRequest = new AssistantRequest("Вспомни исходный план и перечисли этапы", DateTimeOffset.Now, AssistantCapability.ReadProjects,
        History: [new AssistantConversationTurn("assistant", originalPlan), wrongSummary, wrongSummary, wrongSummary, wrongSummary, wrongSummary]);
    await provider.RespondAsync(historyRequest);
    using var postedJson = System.Text.Json.JsonDocument.Parse(posted!);
    var sentMessages = postedJson.RootElement.GetProperty("messages").EnumerateArray().ToArray();
    var finalUserContent = sentMessages[^1].GetProperty("content").GetString()!;
    Assert(finalUserContent.Contains("REGRESSION_CHECK_MARKER"), "Detailed original source was not included in the recall prompt.");
    Assert(finalUserContent.Contains("ПРИОРИТЕТ ИСТОЧНИКОВ ИСТОРИИ"), "Source priority guidance is missing.");
    Assert(finalUserContent.IndexOf("REGRESSION_CHECK_MARKER", StringComparison.Ordinal) < finalUserContent.LastIndexOf("Подготовить демонстрационный релиз", StringComparison.Ordinal), "The complete original plan was not prioritized before short summaries.");
}

static async Task OllamaStreamingResponse()
{
    var handler = new FakeHttpHandler(req => req.Method == HttpMethod.Get
        ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"models\":[{\"name\":\"qwen3:4b-instruct\"}]}") }
        : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"message\":{\"content\":\"Первая часть \"},\"done\":false}\n{\"message\":{\"content\":\"и вторая часть.\"},\"done\":false}\n{\"done\":true}\n") });
    var provider = new OllamaAssistantProvider(new HttpClient(handler), enabled: true);
    var chunks = new List<string>();
    var result = await provider.RespondStreamingAsync(new AssistantRequest("Проверь поток", DateTimeOffset.Now, AssistantCapability.ReadTasks), chunk => { chunks.Add(chunk); return Task.CompletedTask; });
    Assert(result.Handled && result.Message == "Первая часть и вторая часть.", "Streaming response was not assembled correctly.");
    Assert(chunks.Count == 2 && string.Concat(chunks) == result.Message, "Response chunks were not delivered incrementally.");
}
static async Task CanvasWorkspacePersists()
{
    var dir = Temp(); var projectId = Guid.NewGuid();
    var nodes = new CanvasStore(Path.Combine(dir, "Canvas"));
    var connections = new CanvasConnectionStore(Path.Combine(dir, "Connections"));
    var snapshots = new CanvasSnapshotStore(Path.Combine(dir, "Snapshots"));
    var first = await nodes.CreateAsync(new CreateCanvasNodeRequest(projectId, "note", "First", "Body", X: 10, Y: 20));
    var second = await nodes.CreateAsync(new CreateCanvasNodeRequest(projectId, "task", "Second", X: 120, Y: 40));
    var edge = await connections.CreateAsync(new CreateCanvasConnectionRequest(projectId, first.Id, second.Id, "depends on"));
    var snapshot = await snapshots.CreateAsync(projectId, "Before edit", await nodes.GetForProjectAsync(projectId), await connections.GetForProjectAsync(projectId));
    await nodes.UpdateAsync(projectId, first.Id, new UpdateCanvasNodeRequest(Title: "First updated", X: 30));
    var reloadedNodes = new CanvasStore(Path.Combine(dir, "Canvas"));
    var reloadedConnections = new CanvasConnectionStore(Path.Combine(dir, "Connections"));
    var reloadedSnapshots = new CanvasSnapshotStore(Path.Combine(dir, "Snapshots"));
    var current = await reloadedNodes.GetForProjectAsync(projectId);
    var savedEdges = await reloadedConnections.GetForProjectAsync(projectId);
    var savedSnapshots = await reloadedSnapshots.GetForProjectAsync(projectId);
    Assert(current.Count == 2 && current.Single(x => x.Id == first.Id).Title == "First updated", "Canvas node changes did not persist.");
    Assert(savedEdges.Count == 1 && savedEdges[0].Id == edge.Id && savedEdges[0].FromNodeId == first.Id, "Canvas connection did not persist.");
    Assert(savedSnapshots.Count == 1 && savedSnapshots[0].Id == snapshot.Id && savedSnapshots[0].Nodes.Single(x => x.Id == first.Id).Title == "First", "Canvas snapshot did not preserve its original state.");
    Assert(await reloadedConnections.DeleteForNodeAsync(projectId, first.Id) == 1 && (await reloadedConnections.GetForProjectAsync(projectId)).Count == 0, "Deleting a node did not remove its connections.");
}

static async Task BackupRestoreIsSafe()
{
    var dir = Temp(); var data = Path.Combine(dir, "data"); var backups = Path.Combine(dir, "backups");
    Directory.CreateDirectory(data); Directory.CreateDirectory(Path.Combine(data, "Credentials"));
    await File.WriteAllTextAsync(Path.Combine(data, "tasks.json"), "original-state");
    await File.WriteAllTextAsync(Path.Combine(data, "assistant.key"), "local-key");
    await File.WriteAllTextAsync(Path.Combine(data, "Credentials", "google.bin"), "local-token");
    var service = new AtlasBackupService(data, backups);
    var created = await service.CreateAsync();
    var manifest = await service.VerifyArchiveAsync(created.ArchivePath);
    Assert(manifest.FileCount == 1 && manifest.Files.Single().Path == "tasks.json", "Backup included excluded credentials or omitted application data.");
    await File.WriteAllTextAsync(Path.Combine(data, "tasks.json"), "modified-state");
    await File.WriteAllTextAsync(Path.Combine(data, "extra.json"), "keep-extra");
    var restored = await service.RestoreAsync(created.ArchivePath);
    Assert(await File.ReadAllTextAsync(Path.Combine(data, "tasks.json")) == "original-state", "Restore did not replace archived data.");
    Assert(await File.ReadAllTextAsync(Path.Combine(data, "extra.json")) == "keep-extra", "Restore deleted files absent from the archive.");
    Assert(await File.ReadAllTextAsync(Path.Combine(data, "assistant.key")) == "local-key" && await File.ReadAllTextAsync(Path.Combine(data, "Credentials", "google.bin")) == "local-token", "Restore modified local credentials.");
    var safetyManifest = await service.VerifyArchiveAsync(restored.ArchivePath);
    Assert(safetyManifest.Files.Any(x => x.Path == "tasks.json" && x.Length == "modified-state".Length), "Restore did not create a verified safety backup of the current state.");
}

static async Task GoogleCalendarImportIsIdempotent()
{
    var dir = Temp(); var store = new CalendarBlockStore(Path.Combine(dir, "calendar.json"));
    var start = DateTimeOffset.UtcNow.AddHours(2);
    await store.UpsertExternalAsync("Google", "cancel-me", new CreateCalendarBlockRequest("Old", start, start.AddHours(1)));
    var payload = """
    {"items":[
      {"id":"event-1","summary":"Planning","description":"Notes","location":"Office","start":{"dateTime":"2026-12-10T09:00:00+01:00"},"end":{"dateTime":"2026-12-10T10:00:00+01:00"}},
      {"id":"cancel-me","status":"cancelled"},
      {"summary":"Malformed event","start":{"date":"2026-12-11"},"end":{"date":"2026-12-12"}}
    ]}
    """;
    var handler = new FakeHttpHandler(req =>
    {
        Assert(req.Method == HttpMethod.Get, "Calendar import did not use GET.");
        Assert(req.Headers.Authorization?.Parameter == "test-token", "Calendar import did not attach the supplied bearer token.");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(payload) };
    });
    using var client = new HttpClient(handler);
    var first = await GoogleCalendarSync.ImportAsync(store, "test-client", accessToken: "test-token", httpClient: client);
    var second = await GoogleCalendarSync.ImportAsync(store, "test-client", accessToken: "test-token", httpClient: client);
    var all = await store.GetAllAsync(); var imported = all.Single(x => x.ExternalId == "event-1");
    Assert(first.ImportedOrUpdated == 1 && first.Skipped == 1, "Import counts did not reflect valid and malformed events.");
    Assert(second.ImportedOrUpdated == 1 && all.Count(x => x.ExternalId == "event-1") == 1, "Repeated import created a duplicate event.");
    Assert(imported.Title == "Planning" && imported.Notes!.Contains("Office") && imported.Notes.Contains("Notes"), "Imported event details were not preserved.");
    Assert(all.All(x => x.ExternalId != "cancel-me"), "Cancelled remote event was not removed locally.");
}

static async Task GoogleCalendarExportIsIdempotent()
{
    var dir = Temp(); var store = new CalendarBlockStore(Path.Combine(dir, "calendar.json"));
    var start = DateTimeOffset.UtcNow.AddDays(1);
    var local = await store.CreateAsync(new CreateCalendarBlockRequest("Atlas event", start, start.AddHours(1), Notes: "Local note"));
    var calls = 0;
    var handler = new FakeHttpHandler(req =>
    {
        calls++;
        Assert(req.Method == HttpMethod.Post, "Calendar export did not use POST.");
        Assert(req.Headers.Authorization?.Parameter == "test-token", "Calendar export did not attach the supplied bearer token.");
        var json = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        Assert(json.Contains("Atlas event") && json.Contains("Local note"), "Export payload omitted local event fields.");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{\"id\":\"remote-123\"}") };
    });
    using var client = new HttpClient(handler);
    var first = await GoogleCalendarSync.ExportAtlasEventsAsync(store, "test-client", accessToken: "test-token", httpClient: client);
    var second = await GoogleCalendarSync.ExportAtlasEventsAsync(store, "test-client", accessToken: "test-token", httpClient: client);
    var saved = await store.GetByIdAsync(local.Id);
    Assert(first == 1 && second == 0 && calls == 1, "Repeated export created a duplicate remote event.");
    Assert(saved?.ExternalProvider == "Google" && saved.ExternalId == "remote-123", "Export did not attach the remote event ID to the local record.");
}

static async Task GoogleCalendarApiFailureIsSafe()
{
    var dir = Temp(); var store = new CalendarBlockStore(Path.Combine(dir, "calendar.json"));
    var start = DateTimeOffset.UtcNow.AddDays(1);
    var local = await store.CreateAsync(new CreateCalendarBlockRequest("Keep local", start, start.AddHours(1)));
    var handler = new FakeHttpHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable) { Content = new StringContent("offline") });
    using var client = new HttpClient(handler); var failed = false;
    try { await GoogleCalendarSync.ExportAtlasEventsAsync(store, "test-client", accessToken: "test-token", httpClient: client); }
    catch (InvalidOperationException ex) { failed = ex.Message.Contains("503"); }
    var after = await store.GetByIdAsync(local.Id);
    Assert(failed, "Google Calendar HTTP failure was not surfaced to the caller.");
    Assert(after is not null && after.ExternalId is null && after.OriginProvider == "Atlas", "Failed export changed or removed the local event.");
}
sealed class FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(responder(request));
}
sealed class TestAssistantProvider(AssistantProviderKind kind, bool available) : IAssistantProvider
{
    public AssistantProviderKind Kind => kind;
    public string DisplayName => kind.ToString();
    public bool IsAvailable => available;
    public Task<AssistantProviderResponse> RespondAsync(AssistantRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(new AssistantProviderResponse(false, "Not handled."));
}
