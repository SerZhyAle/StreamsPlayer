using System.Globalization;
using Sza.UiKit.Host;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0353 / STRWIN-0385: bridges <see cref="IKitStrings"/> to localized keys in
/// <c>LocalizationService</c>.
/// </summary>
internal sealed class StreamsPlayerKitStrings : IKitStrings
{
    public string Search => LocalizationService.Get("SearchCatalog");
    public string Help => LocalizationService.Get("HelpName");
    public string More => LocalizationService.Get("MoreActionsTip");
    public string Loading => LocalizationService.Get("KitLoading");
    public string Close => LocalizationService.Get("Close");
    public string Cancel => LocalizationService.Get("Cancel");
    public string Ok => LocalizationService.Get("KitOk");
    public string Apply => LocalizationService.Get("ImportApply");
    public string Retry => LocalizationService.Get("FailureRetry");
    public string Reset => LocalizationService.Get("KitReset");
    public string ExpandAll => LocalizationService.Get("SettingsExpandAll");
    public string CollapseAll => LocalizationService.Get("SettingsCollapseAll");
    public string Browse => LocalizationService.Get("KitBrowse");
    public string Copy => LocalizationService.Get("KitCopy");
    public string Columns => LocalizationService.Get("KitColumns");
    public string NothingFound => LocalizationService.Get("SettingsSearchNoResults");
    public string OpensWindow => LocalizationService.Get("KitOpensWindow");
    public string Pending => LocalizationService.Get("KitPending");
    public string CommandFailed => LocalizationService.Get("KitCommandFailed");
    public string PageHelpTip => LocalizationService.Get("HelpTip");
    public string SearchPrompt => LocalizationService.Get("SettingsSearchWatermark");
    public string ClearSearch => LocalizationService.Get("ClearTip");
    public string NavigationName => LocalizationService.Get("SettingsNavMenu");
    public string OptionalStep => LocalizationService.Get("KitOptionalStep");
    public string ChangeShortcut => LocalizationService.Get("KitChangeShortcut");
    public string PressChord => LocalizationService.Get("KitPressChord");
    public string SecretSet => LocalizationService.Get("KitSecretSet");
    public string Clear => LocalizationService.Get("Clear");
    public string OpenInExplorer => LocalizationService.Get("FrameFolderOpen");
    public string PathNotFound => LocalizationService.Get("KitPathNotFound");
    public string ValueNotUnderstood => LocalizationService.Get("KitValueNotUnderstood");
    public string RevertDraft => LocalizationService.Get("KitReset");
    public string StateOff => LocalizationService.Get("BroadcastStateOff");
    public string StateBroken => LocalizationService.Get("KitStateBroken");
    public string StateRestricted => LocalizationService.Get("KitStateRestricted");
    public string Refresh => LocalizationService.Get("KitRefresh");
    public string Filter => LocalizationService.Get("KitFilter");
    public string NothingSelected => LocalizationService.Get("KitNothingSelected");
    public string LoadFailed => LocalizationService.Get("KitLoadFailed");
    public string DetailsPane => LocalizationService.Get("ExchangeDiagnosisDetails");
    public string ViewDetails => LocalizationService.Get("ExchangeDiagnosisDetails");
    public string ViewCompact => LocalizationService.Get("InterfaceSizeCompact");
    public string ViewTiles => LocalizationService.Get("KitViewTiles");
    public string Save => LocalizationService.Get("Save");
    public string Back => LocalizationService.Get("KitBack");
    public string Next => LocalizationService.Get("KitNext");
    public string Finish => LocalizationService.Get("KitFinish");
    public string Skip => LocalizationService.Get("StreamPreferencesSkip");
    public string SaveToFile => LocalizationService.Get("KitSaveToFile");
    public string Checking => LocalizationService.Get("ExchangeDiagnosisRunning");
    public string SecretRepeat => LocalizationService.Get("KitSecretRepeat");
    public string SecretMismatch => LocalizationService.Get("KitSecretMismatch");
    public string Copied => LocalizationService.Get("KitCopied");

    public string OpensWindowTip(string windowTitle) => windowTitle;

    public string SelectedCount(int selected, int total) =>
        string.Format(CultureInfo.CurrentUICulture, "{0} / {1}", selected, total);

    public string SelectedItems(int count) =>
        count.ToString(CultureInfo.CurrentUICulture);

    public string StepOf(int index, int count) =>
        LocalizationService.Format("KitStepOf", index, count);

    public string SecretTooShort(int minLength) =>
        LocalizationService.Format("KitSecretTooShort", minLength);

    public string ExpiresIn(string remaining) => remaining;
}
