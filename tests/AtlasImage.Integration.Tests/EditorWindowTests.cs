using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.EditorUI;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Headless acceptance tests for docs/specs/05 (editor-window): dirty-close prompt, fit-on-open zoom,
/// dynamic menu state and checkmarks, toolbar Brush/Shapes dropdowns and the status-bar zoom menu.
/// </summary>
public sealed class EditorWindowTests
{
    private sealed class NullLauncher : IEditorLauncher
    {
        public void Open(Capture capture) { }
        public void Open(SKBitmap image, double scale, string? sourcePath = null) { }
        public void OpenFile(string filePath) { }
        public void OpenNewBlank(int width = 0, int height = 0) { }
        public bool OpenFromClipboard() => false;
    }

    private sealed class NullNotifier : INotifier
    {
        public void Notify(string title, string body, string? revealFilePath = null) { }
        public void PlayCaptureSound() { }
        public void PlayTickSound() { }
    }

    private sealed class Harness
    {
        public EditorWindow Window { get; }
        public EditorState State { get; }
        public AppSettings Settings { get; }
        public int ClosedCount { get; private set; }

        public Harness(int w = 400, int h = 300, string? sourcePath = null)
        {
            Settings = new AppSettings(new InMemorySettingsStore());
            var doc = new Document(ImageRef.Blank(w, h, 1.0, Rgba.White));
            Window = new EditorWindow(doc, Settings, [], new NullLauncher(), new NullNotifier(), sourcePath);
            var field = typeof(EditorWindow).GetField("_state", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new InvalidOperationException("EditorWindow._state not found");
            State = (EditorState)field.GetValue(Window)!;
            Window.Closed += (_, _) => ClosedCount++;
            Window.Show();
            Pump();
        }

        public void MakeDirty()
        {
            State.Commit(DocumentOps.AddItem(State.Document, new Annotation
            {
                Kind = AnnotationKind.Rect,
                Frame = new RectD(10, 10, 50, 40),
                Style = Style.Default
            }));
            Assert.True(State.IsDirty);
            Pump();
        }
    }

    // ---------------------------------------------------------------- helpers

    private static void Pump(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++)
            Dispatcher.UIThread.RunJobs();
    }

    private static bool PumpUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return true;
            Thread.Sleep(15);
        }
        Dispatcher.UIThread.RunJobs();
        return condition();
    }

    private static string HeaderText(object? header) => header switch
    {
        null => "",
        string s => s,
        TextBlock tb => tb.Text ?? "",
        ContentControl cc => HeaderText(cc.Content),
        _ => header.ToString() ?? ""
    };

    private static string ContentText(object? content) => HeaderText(content);

    private static bool HasCheck(MenuItem mi) => mi.Icon is TextBlock { Text: "✓" };

    private static IEnumerable<T> Descendants<T>(ILogical root) => root.GetLogicalDescendants().OfType<T>();

    private static MenuItem TopMenu(EditorWindow w, string header)
    {
        var menu = Descendants<Menu>(w).First();
        return menu.Items.OfType<MenuItem>().Single(m => HeaderText(m.Header).Replace("_", "") == header);
    }

    private static MenuItem Item(MenuItem parent, string headerStart) =>
        parent.Items.OfType<MenuItem>().First(m => HeaderText(m.Header).StartsWith(headerStart, StringComparison.Ordinal));

    private static void OpenSubmenu(MenuItem top) =>
        top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, top));

    private static void ClickItem(MenuItem mi) => mi.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, mi));

    private static void ClickButton(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));

    private static List<MenuItem> FlyoutItems(Button button)
    {
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout ?? FlyoutBase.GetAttachedFlyout(button));
        // Items may be (re)built lazily when the flyout opens.
        flyout.ShowAt(button);
        Pump();
        var items = flyout.Items.OfType<MenuItem>().ToList();
        flyout.Hide();
        Pump();
        return items;
    }

    private static Window? Prompt(EditorWindow w) =>
        w.OwnedWindows.FirstOrDefault(o => Descendants<TextBlock>(o).Any(t => t.Text == "Do you want to save your screenshot?"));

    private static Button PromptButton(Window prompt, string text) =>
        Descendants<Button>(prompt).Single(b => ContentText(b.Content) == text);

    private static T PrivateField<T>(object target, string name) where T : class =>
        (target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
         ?? throw new InvalidOperationException($"{target.GetType().Name}.{name} not found")).GetValue(target) as T
        ?? throw new InvalidOperationException($"{target.GetType().Name}.{name} is not a {typeof(T).Name}");

    // ---------------------------------------------------------------- A. unsaved-changes prompt

    private static Window? PromptOf(Window w) =>
        w.OwnedWindows.FirstOrDefault(o => Descendants<TextBlock>(o).Any(t => t.Text == "Do you want to save your screenshot?"));

    [AvaloniaTheory]
    [InlineData("Save", UnsavedChangesChoice.Save)]
    [InlineData("Don't Save", UnsavedChangesChoice.DontSave)]
    [InlineData("Cancel", UnsavedChangesChoice.Cancel)]
    public void UnsavedChangesPrompt_ReturnsChosenButton(string button, UnsavedChangesChoice expected)
    {
        var owner = new Window { Width = 600, Height = 400 };
        owner.Show();
        var task = EditorDialogs.ShowUnsavedChangesPromptAsync(owner);
        Assert.True(PumpUntil(() => PromptOf(owner) is not null));
        ClickButton(PromptButton(PromptOf(owner)!, button));
        Assert.True(PumpUntil(() => task.IsCompleted));
        Assert.Equal(expected, task.Result);
        owner.Close();
    }

    [AvaloniaFact]
    public void UnsavedChangesPrompt_TitleBarCloseReturnsCancel()
    {
        var owner = new Window { Width = 600, Height = 400 };
        owner.Show();
        var task = EditorDialogs.ShowUnsavedChangesPromptAsync(owner);
        Assert.True(PumpUntil(() => PromptOf(owner) is not null));
        PromptOf(owner)!.Close();
        Assert.True(PumpUntil(() => task.IsCompleted));
        Assert.Equal(UnsavedChangesChoice.Cancel, task.Result);
        owner.Close();
    }

    [AvaloniaFact]
    public void Close_CleanDocument_ClosesWithoutPrompt()
    {
        var h = new Harness();
        Assert.False(h.State.IsDirty);

        h.Window.Close();
        Pump();

        Assert.Equal(1, h.ClosedCount);
        Assert.Empty(h.Window.OwnedWindows);
    }

    [AvaloniaFact]
    public void Close_DirtyDocument_CancelsAndShowsSingleSavePrompt()
    {
        var h = new Harness();
        h.MakeDirty();

        h.Window.Close();
        h.Window.Close(); // second request while the prompt is pending/open
        Assert.True(PumpUntil(() => Prompt(h.Window) is not null), "unsaved-changes prompt did not appear");
        h.Window.Close(); // third request while the prompt is visible
        Pump();

        Assert.Equal(0, h.ClosedCount);
        Assert.True(h.Window.IsVisible);
        Assert.Equal(1, h.Window.OwnedWindows.Count(o =>
            Descendants<TextBlock>(o).Any(t => t.Text == "Do you want to save your screenshot?")));

        var prompt = Prompt(h.Window)!;
        Assert.Contains(Descendants<TextBlock>(prompt), t => t.Text == "Your changes will be lost if you don't save them.");
        var save = PromptButton(prompt, "Save");
        var cancel = PromptButton(prompt, "Cancel");
        PromptButton(prompt, "Don't Save");
        Assert.True(save.IsDefault);
        Assert.True(cancel.IsCancel);
    }

    [AvaloniaFact]
    public void Close_DirtyDocument_CancelKeepsWindowOpen_ThenDontSaveCloses()
    {
        var h = new Harness();
        h.MakeDirty();

        h.Window.Close();
        Assert.True(PumpUntil(() => Prompt(h.Window) is not null));
        ClickButton(PromptButton(Prompt(h.Window)!, "Cancel"));
        Assert.True(PumpUntil(() => Prompt(h.Window) is null));
        Pump();

        Assert.Equal(0, h.ClosedCount);
        Assert.True(h.Window.IsVisible);
        Assert.True(h.State.IsDirty);

        // A new close request prompts again (Cancel did not confirm the close).
        h.Window.Close();
        Assert.True(PumpUntil(() => Prompt(h.Window) is not null), "prompt should reappear after Cancel");
        ClickButton(PromptButton(Prompt(h.Window)!, "Don't Save"));

        Assert.True(PumpUntil(() => h.ClosedCount == 1), "Don't Save should close the window");
    }

    [AvaloniaFact]
    public void Close_DirtyDocumentWithSourcePath_SaveWritesFileAndCloses()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AtlasEditorWindow_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "capture.png");
        try
        {
            var h = new Harness(120, 80, path);
            h.MakeDirty();
            Assert.False(File.Exists(path));

            h.Window.Close();
            Assert.True(PumpUntil(() => Prompt(h.Window) is not null));
            ClickButton(PromptButton(Prompt(h.Window)!, "Save"));

            Assert.True(PumpUntil(() => h.ClosedCount == 1), "Save on a titled document should save then close");
            Assert.True(File.Exists(path));
            Assert.False(h.State.IsDirty);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* best effort */ }
        }
    }

    // ---------------------------------------------------------------- A2. close with an active inline Text session

    private static (EditorCanvasControl Canvas, TextBox Editor) BeginInlineText(Harness h, string text)
    {
        var canvas = PrivateField<EditorCanvasControl>(h.Window, "_canvas");
        var begin = typeof(EditorCanvasControl).GetMethod("BeginNewText", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("EditorCanvasControl.BeginNewText not found");
        begin.Invoke(canvas, [new PointD(20, 20)]);
        var editor = PrivateField<TextBox>(canvas, "_inlineEditor");
        editor.Text = text;
        Pump();
        Assert.True(canvas.IsEditingText);
        Assert.True(h.State.IsDirty);
        return (canvas, editor);
    }

    [AvaloniaFact]
    public void Close_ActiveInlineText_DontSave_ClosesWithoutException()
    {
        var h = new Harness();
        BeginInlineText(h, "draft text");

        h.Window.Close();
        Assert.True(PumpUntil(() => Prompt(h.Window) is not null), "unsaved-changes prompt did not appear");
        ClickButton(PromptButton(Prompt(h.Window)!, "Don't Save"));

        Assert.True(PumpUntil(() => h.ClosedCount == 1), "Don't Save should close the window");
        Pump();
        Assert.Equal(1, h.ClosedCount);
    }

    [AvaloniaFact]
    public void Close_ActiveInlineText_Save_CommitsTextIntoDocument()
    {
        const string typed = "Hello inline text";
        var dir = Path.Combine(Path.GetTempPath(), "AtlasEditorWindow_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "capture.png");
        try
        {
            var h = new Harness(400, 300, path);
            BeginInlineText(h, typed);

            h.Window.Close();
            Assert.True(PumpUntil(() => Prompt(h.Window) is not null), "unsaved-changes prompt did not appear");
            ClickButton(PromptButton(Prompt(h.Window)!, "Save"));

            Assert.True(PumpUntil(() => h.ClosedCount == 1), "Save on a titled document should save then close");
            Assert.Contains(h.State.Document.Items, i => i.Kind == AnnotationKind.Text && i.Text == typed);
            Assert.True(File.Exists(path));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* best effort */ }
        }
    }

    // ---------------------------------------------------------------- B. initial fit zoom

    [AvaloniaFact]
    public void MinWidth_Is960()
    {
        var h = new Harness();
        Assert.Equal(960, h.Window.MinWidth);
        h.Window.Close();
    }

    [AvaloniaFact]
    public void Open_LargeCapture_FitsBelow100Percent()
    {
        var h = new Harness(3840, 2160);
        Assert.True(PumpUntil(() => h.State.Zoom < 1.0), $"expected fitted zoom < 1, got {h.State.Zoom}");
        Assert.True(h.State.Zoom > 0.05);
        h.Window.Close();
    }

    [AvaloniaFact]
    public void Open_SmallCapture_StaysAt100Percent()
    {
        var h = new Harness(400, 300);
        Pump(6);
        Assert.Equal(1.0, h.State.Zoom);
        h.Window.Close();
    }

    // ---------------------------------------------------------------- C. menu state and checkmarks

    [AvaloniaFact]
    public void Menus_EnableFromState()
    {
        var h = new Harness();
        var edit = TopMenu(h.Window, "Edit");
        var image = TopMenu(h.Window, "Image");
        var layer = TopMenu(h.Window, "Layer");
        OpenSubmenu(edit);
        OpenSubmenu(image);
        OpenSubmenu(layer);
        Pump();

        Assert.False(Item(edit, "Undo").IsEnabled);
        Assert.False(Item(edit, "Redo").IsEnabled);
        Assert.False(Item(edit, "Cut").IsEnabled);
        Assert.False(Item(image, "Crop to Selection").IsEnabled);
        Assert.False(Item(layer, "Delete Layer").IsEnabled);
        Assert.False(Item(layer, "Merge Down").IsEnabled);

        h.State.SelectAllPixels();
        h.State.Commit(DocumentOps.AddLayer(h.State.Document));
        Pump();

        Assert.True(Item(edit, "Undo").IsEnabled);
        Assert.True(Item(edit, "Cut").IsEnabled);
        Assert.True(Item(image, "Crop to Selection").IsEnabled);
        Assert.True(Item(layer, "Delete Layer").IsEnabled);
        Assert.True(Item(layer, "Merge Down").IsEnabled);

        h.State.Undo();
        Pump();
        Assert.True(Item(edit, "Redo").IsEnabled);
        h.Window.Close();
    }

    [AvaloniaFact]
    public void Menus_PasteFollowsClipboardOnSubmenuOpen()
    {
        var h = new Harness();
        var edit = TopMenu(h.Window, "Edit");
        var file = TopMenu(h.Window, "File");
        OpenSubmenu(edit);
        OpenSubmenu(file);
        Pump();

        var hasImage = AtlasImage.Destinations.Win32Clipboard.HasImage();
        Assert.Equal(hasImage, Item(edit, "Paste").IsEnabled);
        Assert.Equal(hasImage, Item(file, "Paste as New Image").IsEnabled);
        h.Window.Close();
    }

    [AvaloniaFact]
    public void Menus_ToolCheckmarkFollowsActiveTool()
    {
        var h = new Harness();
        var tools = TopMenu(h.Window, "Tools");

        h.State.SetTool(EditorTool.Shape);
        Pump();
        OpenSubmenu(tools);
        Pump();
        Assert.True(HasCheck(Item(tools, EditorToolMeta.GetTitle(EditorTool.Shape))));
        Assert.Equal(1, tools.Items.OfType<MenuItem>().Count(HasCheck));

        h.State.SetTool(EditorTool.Brush);
        Pump();
        OpenSubmenu(tools);
        Pump();
        Assert.True(HasCheck(Item(tools, EditorToolMeta.GetTitle(EditorTool.Brush))));
        Assert.False(HasCheck(Item(tools, EditorToolMeta.GetTitle(EditorTool.Shape))));
        h.Window.Close();
    }

    [AvaloniaFact]
    public void Menus_TransparentSelectionCheckmarkResyncs()
    {
        var h = new Harness();
        var image = TopMenu(h.Window, "Image");
        OpenSubmenu(image);
        Pump();
        var trans = Item(image, "Transparent Selection");
        Assert.Equal(h.State.TransparentSelection, HasCheck(trans));

        var before = h.State.TransparentSelection;
        ClickItem(trans);
        Pump();
        Assert.Equal(!before, h.State.TransparentSelection);
        Assert.Equal(h.State.TransparentSelection, HasCheck(trans));

        ClickItem(trans);
        Pump();
        Assert.Equal(before, h.State.TransparentSelection);
        Assert.Equal(before, HasCheck(trans));
        h.Window.Close();
    }

    [AvaloniaFact]
    public void Menus_ViewCheckmarksFollowPrefsAndAppearance()
    {
        var h = new Harness();
        var view = TopMenu(h.Window, "View");
        OpenSubmenu(view);
        Pump();

        Assert.Equal(SessionViewPrefs.ShowInspector, HasCheck(Item(view, "Show / Hide Inspector")));
        Assert.Equal(SessionViewPrefs.ShowRulers, HasCheck(Item(view, "Show / Hide Rulers")));
        Assert.Equal(SessionViewPrefs.ShowGridlines, HasCheck(Item(view, "Show / Hide Gridlines")));
        Assert.Equal(SessionViewPrefs.ShowStatusBar, HasCheck(Item(view, "Show / Hide Status Bar")));

        var appearance = Item(view, "Appearance");
        var expected = h.Settings.Appearance switch
        {
            AppearanceMode.Dark => "Atlas Dark",
            AppearanceMode.Light => "Atlas Light",
            _ => "System (Windows)"
        };
        var checkedItems = appearance.Items.OfType<MenuItem>().Where(HasCheck).ToList();
        Assert.Single(checkedItems);
        Assert.StartsWith(expected, HeaderText(checkedItems[0].Header));
        h.Window.Close();
    }

    // ---------------------------------------------------------------- D. toolbar dropdowns

    private static List<Button> Chevrons(EditorWindow w) =>
        Descendants<Button>(w).Where(b => ContentText(b.Content) == "▾").ToList();

    [AvaloniaFact]
    public void Toolbar_BrushChevronListsKindsAndSelects()
    {
        var h = new Harness();
        var chevrons = Chevrons(h.Window);
        Assert.True(chevrons.Count >= 2, "expected ▾ chevrons for Brush and Shapes");

        var brushTitles = EditorState.ToolbarBrushKinds.Select(EditorToolMeta.GetBrushTitle).ToArray();
        var brushChevron = chevrons.Single(c =>
            FlyoutItems(c).Select(i => HeaderText(i.Header)).SequenceEqual(brushTitles));

        var items = FlyoutItems(brushChevron);
        Assert.Equal(4, items.Count);
        var airbrush = items.Single(i => HeaderText(i.Header) == "Airbrush");
        ClickItem(airbrush);
        Pump();

        Assert.Equal(EditorTool.Brush, h.State.ActiveTool);
        Assert.Equal(BrushKind.Airbrush, h.State.ActiveBrush);

        items = FlyoutItems(brushChevron);
        Assert.True(HasCheck(items.Single(i => HeaderText(i.Header) == "Airbrush")));
        Assert.Equal(1, items.Count(HasCheck));
        h.Window.Close();
    }

    [AvaloniaFact]
    public void Toolbar_ShapesChevronListsGalleryAndSelects()
    {
        var h = new Harness();
        var shapeTitles = EditorState.ShapeGallery.Select(EditorToolMeta.GetShapeTitle).ToArray();
        var shapeChevron = Chevrons(h.Window).Single(c =>
            FlyoutItems(c).Select(i => HeaderText(i.Header)).SequenceEqual(shapeTitles));

        var items = FlyoutItems(shapeChevron);
        Assert.Equal(8, items.Count);
        ClickItem(items.Single(i => HeaderText(i.Header) == "Star"));
        Pump();

        Assert.Equal(EditorTool.Shape, h.State.ActiveTool);
        Assert.Equal(ShapeKind.Star, h.State.ActiveShape);
        items = FlyoutItems(shapeChevron);
        Assert.True(HasCheck(items.Single(i => HeaderText(i.Header) == "Star")));
        Assert.Equal(1, items.Count(HasCheck));
        h.Window.Close();
    }

    // ---------------------------------------------------------------- F. rulers

    [AvaloniaFact]
    public void Rulers_ToggleWhileMovingAndScrolling_DoesNotThrow()
    {
        var original = SessionViewPrefs.ShowRulers;
        try
        {
            var h = new Harness(3000, 2000);
            Pump(6);
            h.State.SetZoom(1);
            Pump(6);
            var scroll = PrivateField<ScrollViewer>(h.Window, "_scrollViewer");

            for (int i = 0; i < 8; i++)
            {
                var before = SessionViewPrefs.ShowRulers;
                h.Window.KeyPress(Key.R, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.None, null);
                Assert.Equal(!before, SessionViewPrefs.ShowRulers);

                h.Window.MouseMove(new Point(200 + i * 40, 150 + i * 25));
                scroll.Offset = new Vector(i * 120, i * 80);
                Pump();
                h.Window.MouseMove(new Point(300 + i * 30, 250 + i * 20));
                scroll.Offset = new Vector(i * 60, i * 160);
                Pump();
            }
            h.Window.Close();
            Pump();
        }
        finally
        {
            SessionViewPrefs.ShowRulers = original;
        }
    }

    // ---------------------------------------------------------------- G. status-bar zoom menu

    private static Button ZoomButton(EditorWindow w, EditorState s) =>
        Descendants<Button>(w).Single(b =>
            b.Flyout is MenuFlyout && ContentText(b.Content) == EditorState.FormatZoomPercent(s.Zoom));

    [AvaloniaFact]
    public void StatusBar_ZoomButtonListsPresetsAndFit()
    {
        var h = new Harness(400, 300);
        Pump(6);
        var zoomButton = ZoomButton(h.Window, h.State);
        Assert.Equal("100%", ContentText(zoomButton.Content));

        var flyout = (MenuFlyout)zoomButton.Flyout!;
        flyout.ShowAt(zoomButton);
        Pump();
        var headers = flyout.Items.OfType<MenuItem>().Select(i => HeaderText(i.Header)).ToList();
        Assert.Equal(["25%", "50%", "75%", "100%", "150%", "200%", "400%", "800%", "Zoom to Fit"], headers);
        Assert.Contains(flyout.Items, i => i is Separator);

        ClickItem(flyout.Items.OfType<MenuItem>().Single(i => HeaderText(i.Header) == "400%"));
        flyout.Hide();
        Pump();
        Assert.Equal(4.0, h.State.Zoom);
        Assert.Equal("400%", ContentText(zoomButton.Content));

        // No static Fit button remains in the status bar.
        Assert.DoesNotContain(Descendants<Button>(h.Window), b => ContentText(b.Content) == "Fit");
        h.Window.Close();
    }
}
