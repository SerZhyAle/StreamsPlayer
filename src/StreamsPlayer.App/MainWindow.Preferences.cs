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

        if (_preferencesStore.IsUnreadable)
        {
            var reloaded = await _preferencesStore.LoadAsync();
            if (_preferencesStore.IsUnreadable)
            {
                SetStatus("MainLoadFailed");
                MessageBox.Show(
                    owner,
                    LocalizationService.Get("MainLoadFailedBody"),
                    LocalizationService.Get("StreamPreferencesTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _streamPreferences = reloaded;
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
                if (await SaveStreamPreferencesAsync(_streamPreferences with { PromptCompleted = true }))
                {
                    _log.Event("STREAM PREFERENCES", "op=launch_prompt", "result=skipped");
                }
            }
            return;
        }

        var updated = new StreamPreferences
        {
            PreferredTopics = dialog.SelectedTopics,
            PromptCompleted = true
        }.Normalize();

        if (!await SaveStreamPreferencesAsync(updated))
        {
            return;
        }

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

    private async Task<bool> SaveStreamPreferencesAsync(StreamPreferences updated)
    {
        try
        {
            await _preferencesStore.SaveAsync(updated);
            _streamPreferences = updated;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Event("STREAM PREFERENCES", "op=save", "ok=false", $"err={exception.GetType().Name}");
            SetStatus("StateSaveFailed");
            return false;
        }
    }
}
