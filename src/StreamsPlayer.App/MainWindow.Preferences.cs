using System.IO;
using System.Windows;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0349: launch topic-preference prompt, Settings editor entry point, and preference persistence.
/// </summary>
public partial class MainWindow
{
    private StreamPreferences _streamPreferences = new();

    private bool StreamPreferencesPromptEligible =>
        _preferencesLoaded &&
        !_catalogStateUnreadable &&
        !_preferencesStore.IsUnreadable &&
        !_streamPreferences.PromptCompleted;

    private async Task AskStreamPreferencesOnLaunchAsync()
    {
        if (!StreamPreferencesPromptEligible)
        {
            return;
        }

        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        await ShowStreamPreferencesDialogAsync(this, isLaunchPrompt: true);
    }

    private async Task EditStreamPreferencesAsync(Window owner)
    {
        if (!_preferencesLoaded)
        {
            return;
        }

        await ShowStreamPreferencesDialogAsync(owner, isLaunchPrompt: false);
    }

    private async Task ShowStreamPreferencesDialogAsync(Window owner, bool isLaunchPrompt)
    {
        var dialog = new StreamPreferencesWindow(
            _streamPreferences.PreferredTopics,
            _state.HideAdultContent,
            isLaunchPrompt)
        {
            Owner = owner
        };

        dialog.ShowDialog();

        if (!dialog.Saved)
        {
            if (isLaunchPrompt && !_streamPreferences.PromptCompleted)
            {
                await SaveStreamPreferencesAsync(_streamPreferences with { PromptCompleted = true });
                _log.Event("STREAM PREFERENCES", "op=launch_prompt", "result=skipped");
            }
            return;
        }

        var updated = new StreamPreferences
        {
            PreferredTopics = dialog.SelectedTopics,
            PromptCompleted = true
        }.Normalize();

        await SaveStreamPreferencesAsync(updated);
        _log.Event("STREAM PREFERENCES",
            isLaunchPrompt ? "op=launch_prompt" : "op=settings_edit",
            $"count={updated.PreferredTopics.Count}");

        if (updated.PreferredTopics.Count > 0)
        {
            _updatingLocalizedOptions = true;
            try
            {
                SelectOptionValue(SortMode, StreamPreferenceSorter.SortModeValue, "Name");
            }
            finally
            {
                _updatingLocalizedOptions = false;
            }
        }

        ApplyFilter();
        ScrollToCatalogStart();
        ScheduleBrowsingSessionSave();
    }

    private async Task SaveStreamPreferencesAsync(StreamPreferences updated)
    {
        _streamPreferences = updated;
        try
        {
            await _preferencesStore.SaveAsync(updated);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Event("STREAM PREFERENCES", "op=save", "ok=false", $"err={exception.GetType().Name}");
        }
    }
}
