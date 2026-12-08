using System.Text.Json;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using Microsoft.Windows.Storage.Pickers;
using Lunora.Dayline.Core;
using TaskState = Lunora.Dayline.Core.TaskStatus;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Path = System.IO.Path;
using Microsoft.UI.Windowing;
using WinRT.Interop;
using Windows.System;
using Windows.UI;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Lunora_Dayline_Desktop;

public sealed partial class MainWindow : Window
{
    private sealed record PlanRow(Guid? TaskId, string TimeLabel, string Title, string MetaLabel, string DurationLabel, bool IsBreak = false, bool CanAct = true);



    private async void PlanComplete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        await _store.UpdateAsync(id, new UpdateTaskRequest(Status: TaskState.Completed));
        _manualPlanOrder.Remove(id); await SaveManualPlanOrderAsync(DateOnly.FromDateTime(DateTime.Today)); await RefreshAsync();
        DaylineResponse.Text = L("Задача выполнена. Оставшаяся часть дня перепланирована.");
    }

    private async void PlanStart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id)) return;
        await _store.UpdateAsync(id, new UpdateTaskRequest(Status: TaskState.InProgress));
        _manualPlanOrder.Remove(id); _manualPlanOrder.Insert(0, id); await SaveManualPlanOrderAsync(DateOnly.FromDateTime(DateTime.Today));
        await RefreshAsync();
        DaylineResponse.Text = L("Задача отмечена как выполняемая. План обновлён.");
    }

    private async void PlanMove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !Guid.TryParse(button.Tag?.ToString(), out var id) || button.CommandParameter is not string direction) return;
        var index = _manualPlanOrder.IndexOf(id); if (index < 0) return;
        var target = direction == "up" ? index - 1 : index + 1; if (target < 0 || target >= _manualPlanOrder.Count) return;
        (_manualPlanOrder[index], _manualPlanOrder[target]) = (_manualPlanOrder[target], _manualPlanOrder[index]);
        await SaveManualPlanOrderAsync(DateOnly.FromDateTime(DateTime.Today));
        await BuildPlanAsync(); DaylineResponse.Text = L("Порядок задач изменён, время блоков пересчитано.");
    }
    private async Task LoadManualPlanOrderAsync(DateOnly date)
    {
        if (_manualPlanOrderDate == date) return;
        _manualPlanOrderDate = date; _manualPlanOrder.Clear();
        try
        {
            if (!File.Exists(PlanOrderPath)) return;
            await using var stream = File.OpenRead(PlanOrderPath);
            var data = await JsonSerializer.DeserializeAsync<Dictionary<string, List<Guid>>>(stream);
            if (data is not null && data.TryGetValue(date.ToString("yyyy-MM-dd"), out var ids)) _manualPlanOrder.AddRange(ids);
        }
        catch { _manualPlanOrder.Clear(); }
    }

    private async Task SaveManualPlanOrderAsync(DateOnly date)
    {
        var path = PlanOrderPath; Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Dictionary<string, List<Guid>> data = [];
        try { if (File.Exists(path)) { await using var input = File.OpenRead(path); data = await JsonSerializer.DeserializeAsync<Dictionary<string, List<Guid>>>(input) ?? []; } } catch { data = []; }
        data[date.ToString("yyyy-MM-dd")] = _manualPlanOrder.ToList();
        var temp = path + ".tmp";
        await using (var output = File.Create(temp)) await JsonSerializer.SerializeAsync(output, data, new JsonSerializerOptions { WriteIndented = true });
        File.Move(temp, path, true);
    }
    private async void BuildPlan_Click(object sender, RoutedEventArgs e) => await BuildPlanAsync();



    private async Task<DaySchedule?> BuildPlanAsync()

    {

        BuildPlanButton.IsEnabled = false;

        PlanSummary.Text = "Распределяю задачи по рабочему времени…";

        try

        {

            var all = await _store.GetAllAsync();

            var today = DateOnly.FromDateTime(DateTime.Today);
            await LoadManualPlanOrderAsync(today);

            var dayStart = today.ToDateTime(TimeOnly.MinValue);
            var dayEnd = today.AddDays(1).ToDateTime(TimeOnly.MinValue);
            var busy = await _calendarStore.GetRangeAsync(new DateTimeOffset(dayStart, TimeZoneInfo.Local.GetUtcOffset(dayStart)), new DateTimeOffset(dayEnd, TimeZoneInfo.Local.GetUtcOffset(dayEnd)));
            var schedule = _planner.Build(all, today, preferredOrder: _manualPlanOrder.Count > 0 ? _manualPlanOrder : null, workdayStart: _plannerSettings.Start, workdayEnd: _plannerSettings.End, focusIntervalMinutes: _plannerSettings.FocusMinutes, breakMinutes: _plannerSettings.BreakMinutes, busyBlocks: busy);
            var activeIds = all.Where(x => x.Status is not TaskState.Completed and not TaskState.Cancelled).Select(x => x.Id).ToHashSet();
            _manualPlanOrder.RemoveAll(id => !activeIds.Contains(id));
            foreach (var item in schedule.Blocks.Where(x => !x.IsBreak))
                if (!_manualPlanOrder.Contains(item.TaskId)) _manualPlanOrder.Add(item.TaskId);
            await SaveManualPlanOrderAsync(today);

            _planRows.Clear();

            foreach (var block in schedule.Blocks)

            {

                var meta = block.IsBreak ? L("Короткая пауза после фокус-блока") : TranslateText(block.PriorityLabel);

                if (block.IsEstimated) meta += " · " + L("примерная оценка");

                if (block.IsOverdue) meta += " · " + L("просрочено");

                _planRows.Add(new PlanRow(block.IsBreak ? null : block.TaskId,
                    $"{block.StartsAt:HH:mm}–{block.EndsAt:HH:mm}",

                    block.Title,

                    meta,
                    block.IsEstimated ? $"≈ {block.DurationMinutes}{(_uiLanguage == "en" ? " min" : " мин")}" : $"{block.DurationMinutes}{(_uiLanguage == "en" ? " min" : " мин")}",
                    block.IsBreak,
                    !block.IsBreak));

            }



            PlanList.Visibility = _planRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            PlanWarnings.Visibility = schedule.Unscheduled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;



            if (schedule.Blocks.Count == 0 && schedule.Unscheduled.Count == 0)

            {

                PlanSummary.Text = "На сегодня нет активных задач, которые можно включить в план.";

            }

            else

            {

                var hours = schedule.TotalMinutes / 60;

                var minutes = schedule.TotalMinutes % 60;

                var workload = _uiLanguage == "en" ? (hours > 0 ? $"{hours} h {minutes} min" : $"{minutes} min") : (hours > 0 ? $"{hours} ч {minutes} мин" : $"{minutes} мин");

                PlanSummary.Text = $"{L("План на сегодня:")} {FormatTaskCount(schedule.Blocks.Count(x => !x.IsBreak))} · {workload}. {L("Учитывается рабочий интервал и занятость в календаре.")}";

                if (schedule.EstimatedTaskCount > 0)

                    PlanSummary.Text += $" {schedule.EstimatedTaskCount}{L(" задач использована предварительная оценка 30 минут.")}";

            }



            if (schedule.Unscheduled.Count > 0)

            {

                var names = string.Join(", ", schedule.Unscheduled.Take(3).Select(x => x.Title));

                var suffix = schedule.Unscheduled.Count > 3 ? " и другие" : "";

                PlanWarnings.Text = $"Не поместились в план ({schedule.Unscheduled.Count}): {names}{suffix}. Их лучше перенести или пересмотреть загрузку.";

            }

            else

            {

                PlanWarnings.Text = "";

            }
            _hasBuiltPlan = true;
            return schedule;

        }

        catch (Exception ex)

        {

            PlanSummary.Text = $"Не удалось составить план: {ex.Message}";

            return null;

        }

        finally

        {

            BuildPlanButton.IsEnabled = true;

        }

    }




}
