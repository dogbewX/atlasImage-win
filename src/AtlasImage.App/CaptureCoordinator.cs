using Avalonia.Threading;
using AtlasImage.CaptureWin;
using AtlasImage.Core;
using AtlasImage.Hotkeys;

namespace AtlasImage.App;

/// <summary>
/// Orchestrates the full capture pipeline: hotkey/menu -> optional countdown -> overlay ->
/// capture -> auto-shrink -> auto-copy/auto-save -> picker/default destination -> notify.
/// </summary>
public sealed class CaptureCoordinator
{
    private readonly Services _services;
    private readonly Win32HotkeyService? _winHotkeys;
    private readonly Action<int?> _onCountdownTick;
    private readonly Action<string> _onAlert;

    private bool _isBusy;
    private bool _countdownActive;
    private CancellationTokenSource? _countdownCts;

    public CaptureCoordinator(
        Services services,
        Win32HotkeyService? winHotkeys,
        Action<int?> onCountdownTick,
        Action<string> onAlert)
    {
        _services = services;
        _winHotkeys = winHotkeys;
        _onCountdownTick = onCountdownTick;
        _onAlert = onAlert;
    }

    public void Trigger(ShortcutAction action, bool adjustLastRegionRequested = false)
    {
        if (action == ShortcutAction.OpenEditorFromClipboard)
        {
            Dispatcher.UIThread.Post(() => _services.Editor.OpenFromClipboard());
            return;
        }

        var decision = FlowPolicy.GetTriggerDecision(_isBusy, _countdownActive);
        if (decision == FlowPolicy.TriggerDecision.CancelCountdown)
        {
            CancelCountdown();
            return;
        }
        if (decision == FlowPolicy.TriggerDecision.Ignore) return;

        _ = RunFlowAsync(action, adjustLastRegionRequested);
    }

    private void CancelCountdown()
    {
        _countdownCts?.Cancel();
    }

    private async Task RunFlowAsync(ShortcutAction action, bool adjustLastRegionRequested)
    {
        _isBusy = true;
        try
        {
            // 1. Optional countdown
            var delay = FlowPolicy.DelaySeconds(action, _services.Settings.CaptureDelaySeconds);
            if (delay > 0)
            {
                var ok = await RunCountdownAsync(delay);
                if (!ok) return;
            }

            // 2. Resolve selection
            var displays = _services.Capturer.GetDisplays();
            var connectedIds = displays.Select(d => d.DisplayId).ToHashSet(StringComparer.Ordinal);
            var primaryId = (displays.FirstOrDefault(d => d.IsPrimary).DisplayId ?? displays.FirstOrDefault().DisplayId) ?? "PRIMARY";

            var plan = FlowPolicy.GetSelectionPlan(
                action,
                _services.Settings.LastRegionRect,
                _services.Settings.LastRegionDisplayId,
                connectedIds);

            CaptureSelection? selection = null;
            switch (plan)
            {
                case FlowPolicy.SelectionPlan.PickArea:
                    selection = await _services.Overlay.PickAreaAsync(initial: null);
                    break;

                case FlowPolicy.SelectionPlan.PickAreaClearingLastRegion:
                    _services.Settings.LastRegionRect = null;
                    _services.Settings.LastRegionDisplayId = null;
                    _services.Notifier.Notify("AtlasImage", "Last region is on a display that is no longer connected.");
                    selection = await _services.Overlay.PickAreaAsync(initial: null);
                    break;

                case FlowPolicy.SelectionPlan.LastRegion lr:
                {
                    var combo = _services.Hotkeys.GetCombo(ShortcutAction.CaptureLastRegion);
                    bool usesAlt = combo?.Modifiers.HasFlag(HotkeyModifiers.Alt) == true;
                    bool adjust = FlowPolicy.AdjustsLastRegion(adjustLastRegionRequested, _services.Hotkeys.IsAltCurrentlyHeld(), usesAlt);
                    selection = adjust
                        ? await _services.Overlay.PickAreaAsync(initial: lr.Rect)
                        : new CaptureSelection.Area(lr.Rect, lr.DisplayId);
                    break;
                }

                case FlowPolicy.SelectionPlan.PickWindow:
                {
                    var windows = await _services.Capturer.GetCapturableWindowsAsync();
                    if (windows.Count == 0)
                        throw new CaptureException(CaptureErrorKind.NothingToCapture);
                    selection = await _services.Overlay.PickWindowAsync(windows);
                    break;
                }

                case FlowPolicy.SelectionPlan.Fullscreen:
                {
                    var cursor = _services.Capturer.GetCursorPosition();
                    var dispId = FlowPolicy.FindDisplayContaining(
                        cursor,
                        displays.Select(d => (d.DisplayId, d.Bounds)).ToList(),
                        primaryId);
                    selection = new CaptureSelection.FullDisplay(dispId);
                    break;
                }

                case FlowPolicy.SelectionPlan.AllDisplays:
                    selection = new CaptureSelection.AllDisplays();
                    break;
            }

            if (selection is null) return; // cancelled quietly

            // Brief pause so overlay window is fully dismissed before desktop capture
            await Task.Delay(60);

            // Remember last area region
            if (selection is CaptureSelection.Area areaSel)
            {
                _services.Settings.LastRegionRect = areaSel.Rect;
                _services.Settings.LastRegionDisplayId = areaSel.DisplayId;
            }

            // 3. Perform capture
            var options = new CaptureOptions(
                IncludeCursor: selection is not CaptureSelection.Window && _services.Settings.IncludeCursor,
                IncludeWindowShadow: _services.Settings.IncludeWindowShadow);

            var capture = await _services.Capturer.CaptureAsync(selection, options);
            if (_services.Settings.AutoResizeLarge)
            {
                var shrunk = ExportBuilder.Downscaled(capture, _services.Settings.AutoResizeMaxPx);
                if (!ReferenceEquals(shrunk.Image, capture.Image)) capture.Image.Dispose();
                capture = shrunk;
            }

            _services.Notifier.PlayCaptureSound();

            try
            {
                var export = ExportBuilder.FromCapture(capture, _services.Settings);

                // 4. Auto destinations (run before picker!)
                var autoIds = FlowPolicy.GetAutoDestinations(
                    _services.Settings.AutoCopyToClipboard,
                    _services.Settings.AutoSaveToFolder);
                var autoMessages = new List<string>();
                string? autoFilePath = null;
                foreach (var aid in autoIds)
                {
                    var dest = _services.Destinations.FirstOrDefault(d => d.Id == aid);
                    if (dest is null) continue;
                    var res = await dest.PerformAsync(export);
                    if (!res.Cancelled && !string.IsNullOrEmpty(res.Message)) autoMessages.Add(res.Message);
                    if (!string.IsNullOrEmpty(res.FilePath)) autoFilePath = res.FilePath;
                }

                // 5. Main destination (remembered default or picker)
                DestinationId? chosenId = null;
                var mainSource = FlowPolicy.GetMainDestinationSource(_services.Settings.DefaultDestination);
                if (mainSource is FlowPolicy.MainDestinationSource.Fixed fx)
                {
                    chosenId = fx.Id;
                }
                else
                {
                    var picked = await _services.Picker.PickAsync(capture, _services.Destinations);
                    if (picked is null)
                    {
                        if (FlowPolicy.GetDiscardOutcome(autoIds.Count > 0) == FlowPolicy.DiscardOutcome.NotifyAutoResult && autoMessages.Count > 0)
                            _services.Notifier.Notify("AtlasImage", string.Join(" · ", autoMessages), autoFilePath);
                        return;
                    }
                    chosenId = picked.Value.Id;
                    _services.Settings.DefaultDestination = FlowPolicy.ResolveNewDefault(_services.Settings.DefaultDestination, picked);
                }

                // Avoid running Clipboard/File twice if already ran as auto-destination
                if (chosenId is { } cid && !autoIds.Contains(cid))
                {
                    var dest = _services.Destinations.FirstOrDefault(d => d.Id == cid);
                    if (dest is not null)
                    {
                        var res = await dest.PerformAsync(export);
                        if (!res.Cancelled && !string.IsNullOrEmpty(res.Message))
                            autoMessages.Add(res.Message);
                        if (!string.IsNullOrEmpty(res.FilePath))
                            autoFilePath = res.FilePath;
                    }
                }

                if (autoMessages.Count > 0)
                    _services.Notifier.Notify("AtlasImage", string.Join(" · ", autoMessages), autoFilePath);
            }
            finally
            {
                capture.Image.Dispose();
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Coordinator", "Capture flow failed", ex);
            if (FlowPolicy.GetErrorOutcome(ex) is FlowPolicy.ErrorOutcome.Alert alert)
                _onAlert(alert.Message);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private async Task<bool> RunCountdownAsync(int seconds)
    {
        _countdownActive = true;
        _countdownCts = new CancellationTokenSource();
        CountdownHudWindow? hud = null;

        _winHotkeys?.SetEscapeCancelHandler(CancelCountdown);
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                hud = new CountdownHudWindow(seconds);
                hud.Show();
            });

            for (int remaining = seconds; remaining >= 1; remaining--)
            {
                int r = remaining;
                _onCountdownTick(r);
                _services.Notifier.PlayTickSound();
                await Dispatcher.UIThread.InvokeAsync(() => hud?.UpdateSeconds(r));
                await Task.Delay(1000, _countdownCts.Token);
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            _winHotkeys?.SetEscapeCancelHandler(null);
            _onCountdownTick(null);
            _countdownActive = false;
            var h = hud;
            await Dispatcher.UIThread.InvokeAsync(() => h?.Close());
            _countdownCts?.Dispose();
            _countdownCts = null;
        }
    }
}
