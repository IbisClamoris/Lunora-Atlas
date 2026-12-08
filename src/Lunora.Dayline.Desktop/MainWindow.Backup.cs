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
    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this));
            var picker = new FileOpenPicker(windowId)
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                CommitButtonText = L("Выбрать резервную копию"),
                ViewMode = PickerViewMode.List,
                FileTypeFilter = { ".zip" }
            };
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var service = new AtlasBackupService();
            BackupStatus.Text = "Проверяю архив…";
            var manifest = await service.VerifyArchiveAsync(file.Path);
            var preview = $"Дата копии: {manifest.CreatedAt.LocalDateTime:dd.MM.yyyy HH:mm}\nФайлов: {manifest.FileCount}\nРазмер исходных данных: {manifest.TotalBytes / 1024d:N0} КБ\n\nПеред восстановлением Atlas автоматически создаст отдельную резервную копию текущих данных. OAuth-токены и ключи останутся на этом компьютере.\n\nФайлы из архива будут восстановлены поверх текущих. Файлы, отсутствующие в архиве, удаляться не будут. После завершения потребуется перезапустить Atlas.";
            var confirm = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "Восстановить резервную копию?",
                Content = preview,
                PrimaryButtonText = "Восстановить",
                CloseButtonText = "Отмена",
                DefaultButton = ContentDialogButton.Close
            };
            if (await ShowLocalizedDialogAsync(confirm) != ContentDialogResult.Primary) { BackupStatus.Text = "Восстановление отменено"; return; }

            BackupStatus.Text = "Сохраняю текущее состояние и восстанавливаю данные…";
            var result = await service.RestoreAsync(file.Path);
            BackupStatus.Text = $"Восстановлено · {manifest.FileCount} файлов";
            BackupSummaryStatus.Text = "Требуется перезапуск после восстановления";
            var done = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = L("Восстановление завершено"),
                Content = L($"Данные восстановлены из копии от {manifest.CreatedAt.LocalDateTime:dd.MM.yyyy HH:mm}.\n\nТекущая версия данных сохранена отдельно: {result.ArchivePath}\n\nПерезапусти Atlas, чтобы загрузить восстановленные данные."),
                CloseButtonText = L("Понятно")
            };
            await ShowLocalizedDialogAsync(done);
        }
        catch (Exception ex)
        {
            BackupStatus.Text = "Восстановление не выполнено";
            DaylineResponse.Text = L("Ошибка восстановления резервной копии: ") + ex.Message;
        }
        finally { if (_languageInitialized) ApplyLanguageToVisualTree(); }
    }
    private static string GetBackupFolder()
    {
        var config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Backups", "backup-location.txt");
        if (File.Exists(config))
        {
            var saved = File.ReadAllText(config).Trim();
            if (!string.IsNullOrWhiteSpace(saved)) return saved;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Backups", "Dayline");
    }

    private static void SaveBackupFolder(string folder)
    {
        var config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Backups", "backup-location.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, folder);
    }
    private async Task LoadBackupSummaryAsync()
    {
        try
        {
            var folder = GetBackupFolder();
            var latest = Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("Lunora-Dayline-*.zip").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault() : null;
            if (latest is null) { BackupSummaryStatus.Text = "Резервная копия ещё не создана"; return; }
            var manifest = await new AtlasBackupService().VerifyArchiveAsync(latest.FullName);
            BackupSummaryStatus.Text = $"Последняя копия · {manifest.CreatedAt.LocalDateTime:dd.MM.yyyy HH:mm}";
        }
        catch { BackupSummaryStatus.Text = "Последняя копия требует проверки"; }
        finally { if (_languageInitialized) ApplyLanguageToVisualTree(); }
    }
    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this));
            var picker = new FolderPicker(windowId)
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                CommitButtonText = L("Сохранять резервные копии здесь")
            };
            var selectedFolder = await picker.PickSingleFolderAsync();
            if (selectedFolder is null) return;

            var folder = selectedFolder.Path;
            SaveBackupFolder(folder);
            BackupStatus.Text = "Создаю и проверяю архив…";
            var dataRoot = Environment.GetEnvironmentVariable("LUNORA_DAYLINE_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
            var service = new AtlasBackupService(dataRoot, folder);
            var result = await service.CreateAsync();
            BackupStatus.Text = $"Готово · {result.FileCount} файлов · {result.TotalBytes / 1024d:N0} КБ";
            BackupSummaryStatus.Text = $"Последняя копия · {result.CreatedAt:dd.MM.yyyy HH:mm}";
            DaylineResponse.Text = $"Резервная копия создана и проверена: {result.ArchivePath}";
        }
        catch (Exception ex)
        {
            BackupStatus.Text = "Не удалось создать копию";
            DaylineResponse.Text = L("Ошибка резервного копирования: ") + ex.Message;
        }
        finally { if (_languageInitialized) ApplyLanguageToVisualTree(); }
    }
}
