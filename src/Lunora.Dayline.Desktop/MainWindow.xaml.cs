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
    private const string AppGoogleOAuthClientId = "583337194651-c7hpbu368m4f23b6784c3tp0vc8ca9ig.apps.googleusercontent.com";

    private sealed record PlanChangeAuditItem(Guid TaskId, string TaskTitle, DateTimeOffset? PreviousDueAt, DateTimeOffset NewDueAt, string Reason);
    private sealed record PlanChangeAuditEntry(Guid Id, DateTimeOffset AppliedAt, string Project, IReadOnlyList<PlanChangeAuditItem> Changes, IReadOnlyList<string> DependencyNotes, IReadOnlyList<string> UnchangedTasks) { public DateTimeOffset? UndoneAt { get; init; } }
    private sealed record TimelineChangeEntry(Guid Id, DateTimeOffset AppliedAt, string Project, Guid TaskId, string TaskTitle, DateTimeOffset? PreviousStart, DateTimeOffset? PreviousEnd, DateTimeOffset? PreviousDue, DateTimeOffset? NewStart, DateTimeOffset? NewEnd, DateTimeOffset? NewDue, DateTimeOffset? UndoneAt = null);
    private string TimelineChangePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "timeline-change-history.json");
    private string PlanChangeAuditPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "plan-change-history.json");    private readonly TaskStore _store = new();
    private readonly TaskDependencyStore _taskDependencyStore = new();
    private readonly ProjectStageStore _assistantStageStore = new();
    private readonly AtlasConversationStore _atlasConversationStore = new();
    private Guid? _activeAtlasConversationId;
    private bool _loadingAtlasConversationList;
    private IReadOnlyList<TaskDependency> _projectTaskDependencies = [];

    private readonly ObservableCollection<DaylineTask> _tasks = [];

    private readonly ObservableCollection<PlanRow> _planRows = [];
    private readonly List<Guid> _manualPlanOrder = [];
    private DateOnly? _manualPlanOrderDate;
    private string PlanOrderPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline", "plan-order.json");

    private readonly CalendarBlockStore _calendarStore = new();
    private sealed record CalendarEventRow(Guid Id, string TimeLabel, string Title, string Meta);
    private readonly ObservableCollection<CalendarEventRow> _calendarEvents = [];
    private DispatcherTimer? _calendarSyncTimer;
    private bool _calendarSyncRunning;
    private DateOnly _calendarCursor = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly _calendarSelectedDate = DateOnly.FromDateTime(DateTime.Today);
    private string _calendarMode = "month";
    private readonly ObservableCollection<CalendarEventRow> _calendarSelectedEvents = [];

    private readonly Dictionary<Guid, Border> _canvasNodeViews = [];
    private readonly HashSet<Guid> _selectedCanvasNodes = [];
    private Dictionary<Guid, DaylineTask> _canvasTaskLookup = [];
    private IReadOnlyList<ProjectStage> _projectStagesForCanvas = [];
    private bool _marqueeSelecting;
    private bool _marqueeAdditive;
    private Windows.Foundation.Point _marqueeStart;
    private Rectangle? _marqueeVisual;

    private Guid? _dragNodeId;

    private Windows.Foundation.Point _dragStart;

    private double _dragOriginX;

    private double _dragOriginY;

    private bool _canvasDragMoved;

    private readonly Dictionary<Guid, (double X, double Y)> _groupDragOrigins = [];

    private bool _canvasPanning;
    private double _miniMapScale = 1;
    private Rectangle? _miniMapViewport;

    private Windows.Foundation.Point _canvasPanStart;

    private double _canvasPanStartHorizontal;

    private double _canvasPanStartVertical;

    private readonly ObservableCollection<AtlasProject> _projects = [];
    private readonly ObservableCollection<ProjectListRow> _projectRows = [];
    private readonly ProjectStageStore _projectStageStore = new();
    private readonly ObservableCollection<ReferenceRow> _references = [];

    private AtlasProject? _selectedProject;

    private string _currentView = "today";
    private Guid? _atlasSelectedProjectId;



    private void AtlasShortcutPanel_Loaded(object sender, RoutedEventArgs e)
    {
        if (AtlasShortcutIconBadge.Resources["AtlasShortcutIconPulse"] is Microsoft.UI.Xaml.Media.Animation.Storyboard pulse)
            pulse.Begin();
    }
    public MainWindow()

    {

        InitializeComponent();

        _systemUiSettings.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if ((AppearanceModePicker.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "system")
                ApplyAppearance();
        });

        ApplyTitleBarTheme();

        TasksList.ItemsSource = _tasks;

        PlanList.ItemsSource = _planRows;
        CalendarEventsList.ItemsSource = _calendarEvents;
        CalendarEventDate.Date = DateTimeOffset.Now; CalendarEventEndDate.Date = DateTimeOffset.Now; CalendarEventStart.Time = new TimeSpan(10,0,0); CalendarEventEnd.Time = new TimeSpan(11,0,0);

        ProjectsList.ItemsSource = _projects;

        ProjectReferencesList.ItemsSource = _references;

        DateLabel.Text = DateTime.Now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture).ToUpperInvariant();

        SetActiveNavigation();

        _ = InitializeAsync();

    }




}





























public sealed record CanvasTaskOption(Guid Id, string Label);
