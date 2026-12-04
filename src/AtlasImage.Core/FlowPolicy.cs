namespace AtlasImage.Core;

/// <summary>
/// Pure capture flow decisions mirrored from Mac AtlasImage spec 08.
/// </summary>
public static class FlowPolicy
{
    public enum TriggerDecision { Start, Ignore, CancelCountdown }

    public abstract record SelectionPlan
    {
        public sealed record PickArea : SelectionPlan;
        public sealed record PickWindow : SelectionPlan;
        public sealed record Fullscreen : SelectionPlan;
        public sealed record AllDisplays : SelectionPlan;
        public sealed record LastRegion(RectD Rect, string DisplayId) : SelectionPlan;
        public sealed record PickAreaClearingLastRegion : SelectionPlan;
        public sealed record Nothing : SelectionPlan;
    }

    public abstract record MainDestinationSource
    {
        public sealed record Fixed(DestinationId Id) : MainDestinationSource;
        public sealed record AskPicker : MainDestinationSource;
    }

    public enum DiscardOutcome { Silent, NotifyAutoResult }

    public abstract record ErrorOutcome
    {
        public sealed record Silent : ErrorOutcome;
        public sealed record Alert(string Message) : ErrorOutcome;
    }

    public const double CaptureDeadlineSeconds = 30;
    public const double PrimaryCapturerTimeoutSeconds = 8;

    public static CaptureException DeadlineExceededError() =>
        new(CaptureErrorKind.Underlying,
            $"The capture did not finish within {(int)CaptureDeadlineSeconds} seconds. Try again, or quit and reopen AtlasImage.");

    public static TriggerDecision GetTriggerDecision(bool isBusy, bool countdownActive)
    {
        if (countdownActive) return TriggerDecision.CancelCountdown;
        return isBusy ? TriggerDecision.Ignore : TriggerDecision.Start;
    }

    public static int DelaySeconds(ShortcutAction action, int configured) =>
        action == ShortcutAction.CaptureWithDelay ? (configured > 0 ? configured : 3) : 0;

    public static SelectionPlan GetSelectionPlan(
        ShortcutAction action,
        RectD? lastRegionRect,
        string? lastRegionDisplayId,
        IReadOnlySet<string> connectedDisplayIds)
    {
        return action switch
        {
            ShortcutAction.CaptureArea or ShortcutAction.CaptureWithDelay => new SelectionPlan.PickArea(),
            ShortcutAction.CaptureWindow => new SelectionPlan.PickWindow(),
            ShortcutAction.CaptureFullscreen => new SelectionPlan.Fullscreen(),
            ShortcutAction.CaptureAllDisplays => new SelectionPlan.AllDisplays(),
            ShortcutAction.CaptureLastRegion => lastRegionRect is { } r && !string.IsNullOrEmpty(lastRegionDisplayId)
                ? (connectedDisplayIds.Contains(lastRegionDisplayId)
                    ? new SelectionPlan.LastRegion(r, lastRegionDisplayId)
                    : new SelectionPlan.PickAreaClearingLastRegion())
                : new SelectionPlan.PickArea(),
            ShortcutAction.OpenEditorFromClipboard => new SelectionPlan.Nothing(),
            _ => new SelectionPlan.Nothing()
        };
    }

    public static bool AdjustsLastRegion(bool requested, bool altHeld, bool shortcutUsesAlt) =>
        requested || (altHeld && !shortcutUsesAlt);

    public static string FindDisplayContaining(
        PointD point,
        IReadOnlyList<(string Id, RectD Frame)> displays,
        string primaryDisplayId)
    {
        foreach (var (id, frame) in displays)
            if (frame.Contains(point)) return id;
        return primaryDisplayId;
    }

    public static IReadOnlyList<DestinationId> GetAutoDestinations(bool autoCopy, bool autoSave)
    {
        var list = new List<DestinationId>(2);
        if (autoCopy) list.Add(DestinationId.Clipboard);
        if (autoSave) list.Add(DestinationId.File);
        return list;
    }

    public static MainDestinationSource GetMainDestinationSource(DestinationId? defaultDestination) =>
        defaultDestination is { } d ? new MainDestinationSource.Fixed(d) : new MainDestinationSource.AskPicker();

    public static DestinationId? ResolveNewDefault(DestinationId? current, (DestinationId Id, bool Remember)? picked) =>
        picked is { Remember: true } p ? p.Id : current;

    public static DiscardOutcome GetDiscardOutcome(bool autoDestinationsRan) =>
        autoDestinationsRan ? DiscardOutcome.NotifyAutoResult : DiscardOutcome.Silent;

    public static ErrorOutcome GetErrorOutcome(Exception ex)
    {
        if (ex is OperationCanceledException) return new ErrorOutcome.Silent();
        if (ex is CaptureException ce)
        {
            return ce.Kind switch
            {
                CaptureErrorKind.Cancelled => new ErrorOutcome.Silent(),
                CaptureErrorKind.NothingToCapture => new ErrorOutcome.Alert("There was nothing to capture."),
                _ => new ErrorOutcome.Alert(ce.Message)
            };
        }
        return new ErrorOutcome.Alert(ex.Message);
    }
}
