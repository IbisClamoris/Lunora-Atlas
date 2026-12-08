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
    private void ClearAtlasTranscript()
    {
        AtlasTranscriptPanel.Children.Clear();
        AtlasTranscriptPanel.Visibility = Visibility.Visible;
        DaylineResponse.Visibility = Visibility.Collapsed;
    }

    private Microsoft.UI.Xaml.Controls.RichTextBlock AddAtlasMessageCard(string role, string content)
    {
        var isUser = role == "Ты";
        var cardContent = new StackPanel { Spacing = 7 };
        cardContent.Children.Add(new TextBlock
        {
            Text = L(role),
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasAccentBrush"]
        });
        var body = new Microsoft.UI.Xaml.Controls.RichTextBlock
        {
            FontSize = 14,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasTextBrush"],
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            MaxWidth = 900,
            LineHeight = 22
        };
        RenderAtlasMarkdown(body, content);
        cardContent.Children.Add(body);
        var card = new Border
        {
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[isUser ? "AtlasSurfaceBrush" : "AtlasSagePanelBrush"],
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AtlasBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 11, 14, 11),
            MaxWidth = 980,
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Child = cardContent
        };
        AtlasTranscriptPanel.Children.Add(card);
        return body;
    }

    private void RenderAtlasMarkdown(Microsoft.UI.Xaml.Controls.RichTextBlock target, string markdown)
    {
        target.Blocks.Clear();
        var lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        var inCode = false;
        var codeLines = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (!inCode) { inCode = true; codeLines.Clear(); }
                else
                {
                    var codeParagraph = new Microsoft.UI.Xaml.Documents.Paragraph { Margin = new Thickness(0, 5, 0, 8) };
                    codeParagraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
                    {
                        Text = string.Join("\n", codeLines),
                        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono")
                    });
                    target.Blocks.Add(codeParagraph);
                    inCode = false;
                }
                continue;
            }
            if (inCode) { codeLines.Add(line); continue; }
            if (string.IsNullOrWhiteSpace(line)) continue;

            var heading = Regex.Match(line, @"^(#{1,3})\s+(.+)$");
            var bullet = Regex.Match(line, @"^\s*[-*+]\s+(.+)$");
            var numbered = Regex.Match(line, @"^\s*\d+[.)]\s+(.+)$");
            var paragraph = new Microsoft.UI.Xaml.Documents.Paragraph
            {
                Margin = new Thickness(0, heading.Success ? 7 : 2, 0, heading.Success ? 4 : 3)
            };
            if (heading.Success)
            {
                paragraph.FontSize = heading.Groups[1].Length == 1 ? 18 : heading.Groups[1].Length == 2 ? 16 : 14;
                paragraph.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                AddAtlasInlineMarkdown(paragraph, heading.Groups[2].Value);
            }
            else if (bullet.Success)
            {
                paragraph.Margin = new Thickness(12, 1, 0, 2);
                paragraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "• " });
                AddAtlasInlineMarkdown(paragraph, bullet.Groups[1].Value);
            }
            else if (numbered.Success)
            {
                paragraph.Margin = new Thickness(12, 1, 0, 2);
                var prefix = Regex.Match(line, @"^\s*\d+[.)]").Value.Trim();
                paragraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = prefix + " " });
                AddAtlasInlineMarkdown(paragraph, numbered.Groups[1].Value);
            }
            else AddAtlasInlineMarkdown(paragraph, line);
            target.Blocks.Add(paragraph);
        }
        if (inCode && codeLines.Count > 0)
        {
            var codeParagraph = new Microsoft.UI.Xaml.Documents.Paragraph { Margin = new Thickness(0, 5, 0, 8) };
            codeParagraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = string.Join("\n", codeLines), FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono") });
            target.Blocks.Add(codeParagraph);
        }
    }

    private void AddAtlasInlineMarkdown(Microsoft.UI.Xaml.Documents.Paragraph paragraph, string text)
    {
        var pattern = new Regex(@"(\*\*(.+?)\*\*|`([^`]+)`|\*(.+?)\*)");
        var position = 0;
        foreach (Match match in pattern.Matches(text))
        {
            if (match.Index > position)
                paragraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = text[position..match.Index] });
            if (match.Groups[2].Success)
                paragraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = match.Groups[2].Value, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            else if (match.Groups[3].Success)
                paragraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = match.Groups[3].Value, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono") });
            else if (match.Groups[4].Success)
                paragraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = match.Groups[4].Value, FontStyle = Windows.UI.Text.FontStyle.Italic });
            position = match.Index + match.Length;
        }
        if (position < text.Length)
            paragraph.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = text[position..] });
    }

    private void RenderAtlasConversationCards(IReadOnlyList<AssistantConversationTurn> turns)
    {
        ClearAtlasTranscript();
        if (turns.Count == 0)
        {
            AddAtlasMessageCard("Атлас", L("Новый диалог. Напиши, с чего начнём."));
            return;
        }
        foreach (var turn in turns)
            AddAtlasMessageCard(turn.Role == "user" ? "Ты" : "Атлас", turn.Content);
    }

    private async Task RefreshAtlasConversationListAsync()
    {
        _loadingAtlasConversationList = true; var conversations = await _atlasConversationStore.GetAllAsync(); AtlasConversationList.Items.Clear();
        foreach (var item in conversations.Where(x => x.ProjectId == _atlasSelectedProjectId)) AtlasConversationList.Items.Add(new ListViewItem { Content = item.Title == "Новый диалог" ? L("Новый диалог") : item.Title, Tag = item.Id, IsSelected = item.Id == _activeAtlasConversationId });
        _loadingAtlasConversationList = false;
    }
    private void ClearAtlasAnalysisPanels()
    {
        AtlasAnalyticsPanel.Visibility = Visibility.Collapsed;
        AtlasInsightPanel.Visibility = Visibility.Collapsed;
    }

    private async Task CreateAtlasConversationAsync()
    {
        ClearAtlasAnalysisPanels();
        var projectName = AtlasProjectSelector.SelectedItem is ComboBoxItem item && _atlasSelectedProjectId is not null ? item.Content?.ToString() : null;
        var created = await _atlasConversationStore.CreateAsync(_atlasSelectedProjectId, projectName); _activeAtlasConversationId = created.Id; RenderAtlasConversationCards(Array.Empty<AssistantConversationTurn>()); await RefreshAtlasConversationListAsync();
    }
    private async Task OpenAtlasConversationAsync(Guid id)
    {
        ClearAtlasAnalysisPanels();
        var conversation = await _atlasConversationStore.GetAsync(id); if (conversation is null) return; _activeAtlasConversationId = id;
        RenderAtlasConversationCards(conversation.Turns);
        await RefreshAtlasConversationListAsync(); AssistantChatScroll.ChangeView(null, AssistantChatScroll.ScrollableHeight, null, true);
    }
    private async void AtlasNewConversation_Click(object sender, RoutedEventArgs e) => await CreateAtlasConversationAsync();
    private async void AtlasConversationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (_loadingAtlasConversationList || AtlasConversationList.SelectedItem is not ListViewItem item || item.Tag is not Guid id || id == _activeAtlasConversationId) return; await OpenAtlasConversationAsync(id); }
    private async void AtlasRenameConversation_Click(object sender, RoutedEventArgs e)
    {
        if (_activeAtlasConversationId is not Guid id) return; var input = new TextBox { Text = AtlasConversationList.SelectedItem is ListViewItem item ? item.Content?.ToString() : "", Width = 360 };
        var dialog = new ContentDialog { XamlRoot = Content.XamlRoot, Title = "Переименовать диалог", Content = input, PrimaryButtonText = "Сохранить", CloseButtonText = "Отмена", DefaultButton = ContentDialogButton.Primary };
        if (await ShowLocalizedDialogAsync(dialog) == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text)) { await _atlasConversationStore.RenameAsync(id, input.Text); await RefreshAtlasConversationListAsync(); }
    }
    private async void AtlasDeleteConversation_Click(object sender, RoutedEventArgs e)
    {
        var selectedItem = AtlasConversationList.SelectedItem as ListViewItem;
        var targetId = selectedItem?.Tag is Guid selectedId ? selectedId : _activeAtlasConversationId;
        if (targetId is not Guid id) return;

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Удалить диалог?",
            Content = "Переписка будет удалена без возможности восстановления.",
            PrimaryButtonText = "Удалить",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await ShowLocalizedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        await _atlasConversationStore.DeleteAsync(id);
        if (_activeAtlasConversationId == id) _activeAtlasConversationId = null;
        var remaining = (await _atlasConversationStore.GetAllAsync()).Where(x => x.ProjectId == _atlasSelectedProjectId).ToArray();
        if (remaining.Length > 0) await OpenAtlasConversationAsync(remaining[0].Id);
        else await CreateAtlasConversationAsync();
        AssistantProviderStatus.Text = L("Диалог удалён.");
    }

}
