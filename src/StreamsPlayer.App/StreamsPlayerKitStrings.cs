using System.Globalization;
using Sza.UiKit.Host;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0353: bridges <see cref="IKitStrings"/> to existing 0-placeholder keys in
/// <c>LocalizationService</c> and house-style English defaults for kit-only labels.
/// </summary>
internal sealed class StreamsPlayerKitStrings : IKitStrings
{
    public string Search => LocalizationService.Get("SearchCatalog");
    public string Help => LocalizationService.Get("HelpName");
    public string More => LocalizationService.Get("MoreActionsTip");
    public string Loading => "Loading..";
    public string Close => LocalizationService.Get("Close");
    public string Cancel => LocalizationService.Get("Cancel");
    public string Ok => "OK";
    public string Apply => LocalizationService.Get("ImportApply");
    public string Retry => LocalizationService.Get("FailureRetry");
    public string Reset => "Reset";
    public string ExpandAll => LocalizationService.Get("SettingsExpandAll");
    public string CollapseAll => LocalizationService.Get("SettingsCollapseAll");
    public string Browse => "Browse..";
    public string Copy => "Copy";
    public string Columns => "Columns";
    public string NothingFound => LocalizationService.Get("SettingsSearchNoResults");
    public string OpensWindow => "Opens in a separate window";
    public string Pending => "Pending";
    public string CommandFailed => "Command failed";
    public string PageHelpTip => LocalizationService.Get("HelpTip");
    public string SearchPrompt => LocalizationService.Get("SettingsSearchWatermark");
    public string ClearSearch => LocalizationService.Get("ClearTip");
    public string NavigationName => LocalizationService.Get("SettingsNavMenu");
    public string OptionalStep => "Optional";
    public string ChangeShortcut => "Assign..";
    public string PressChord => "New shortcut (a modifier is required):";
    public string SecretSet => "Set";
    public string Clear => LocalizationService.Get("Clear");
    public string OpenInExplorer => LocalizationService.Get("FrameFolderOpen");
    public string PathNotFound => "Path not found";
    public string ValueNotUnderstood => "Invalid value";
    public string RevertDraft => "Reset";
    public string StateOff => LocalizationService.Get("BroadcastStateOff");
    public string StateBroken => "Unavailable";
    public string StateRestricted => "Restricted";
    public string Refresh => "Refresh";
    public string Filter => "Filter";
    public string NothingSelected => "Nothing selected";
    public string LoadFailed => "Failed to load";
    public string DetailsPane => LocalizationService.Get("ExchangeDiagnosisDetails");
    public string ViewDetails => LocalizationService.Get("ExchangeDiagnosisDetails");
    public string ViewCompact => LocalizationService.Get("InterfaceSizeCompact");
    public string ViewTiles => "Tiles";
    public string Save => LocalizationService.Get("Save");
    public string Back => "Back";
    public string Next => "Next";
    public string Finish => "Finish";
    public string Skip => LocalizationService.Get("StreamPreferencesSkip");
    public string SaveToFile => "Export..";
    public string Checking => LocalizationService.Get("ExchangeDiagnosisRunning");
    public string SecretRepeat => "Repeat password";
    public string SecretMismatch => "Passwords do not match";
    public string Copied => "Copied";

    public string OpensWindowTip(string windowTitle) => windowTitle;

    public string SelectedCount(int selected, int total) =>
        string.Format(CultureInfo.CurrentUICulture, "{0} / {1}", selected, total);

    public string SelectedItems(int count) =>
        count.ToString(CultureInfo.CurrentUICulture);

    public string StepOf(int index, int count) =>
        string.Format(CultureInfo.CurrentUICulture, "Step {0} of {1}", index, count);

    public string SecretTooShort(int minLength) =>
        string.Format(CultureInfo.CurrentUICulture, "Minimum length: {0}", minLength);

    public string ExpiresIn(string remaining) => remaining;
}
