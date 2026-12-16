using AtlasImage.Annotations;
using AtlasImage.Core;

namespace AtlasImage.EditorUI;

/// <summary>
/// Owns the document side of an inline Text / Bullet edit: which item is being edited and the
/// one-shot commit of the typed text. UI teardown (hiding the TextBox, focus) is the caller's job.
/// Commits are idempotent and re-entrancy safe, and a tool switch commits the active edit.
/// </summary>
public sealed class InlineTextEditSession
{
    private readonly EditorState _state;
    private readonly Func<string?> _currentText;
    private bool _committingInlineEdit;

    public Guid? ItemId { get; private set; }
    public bool IsBullet { get; private set; }
    public bool IsActive => ItemId is not null;

    public InlineTextEditSession(EditorState state, Func<string?> currentText)
    {
        _state = state;
        _currentText = currentText;
        _state.ToolChanging += _ =>
        {
            if (IsActive) Commit(_currentText());
        };
    }

    public void Begin(Guid itemId, bool isBullet)
    {
        ItemId = itemId;
        IsBullet = isBullet;
    }

    /// <summary>Applies the edit exactly once. Returns false when inactive or already committing.</summary>
    public bool Commit(string? text)
    {
        if (_committingInlineEdit || ItemId is not { } id) return false;
        _committingInlineEdit = true;
        try
        {
            var isBullet = IsBullet;
            End();
            text ??= string.Empty;

            var existing = _state.Document.Items.FirstOrDefault(i => i.Id == id);
            if (existing is null) return true;

            if (isBullet)
            {
                var updated = existing with { Text = text.Trim(), Number = int.TryParse(text.Trim(), out var n) ? n : existing.Number };
                _state.Commit(DocumentOps.UpdateItem(_state.Document, updated));
            }
            else if (string.IsNullOrWhiteSpace(text))
            {
                _state.Commit(DocumentOps.RemoveItems(_state.Document, new HashSet<Guid> { id }));
            }
            else
            {
                var ts = existing.TextStyle ?? _state.DefaultTextStyle;
                var lines = text.Replace("\r\n", "\n").Split('\n');
                var h = Math.Max(existing.Frame.Height, lines.Length * ts.FontSize * 1.35 + 8);
                var w = Math.Max(existing.Frame.Width, lines.Max(l => l.Length) * ts.FontSize * 0.62 + 16);
                var updated = existing with { Text = text, Frame = new RectD(existing.Frame.X, existing.Frame.Y, w, h) };
                _state.Commit(DocumentOps.UpdateItem(_state.Document, updated));
            }
            return true;
        }
        finally
        {
            _committingInlineEdit = false;
        }
    }

    /// <summary>Ends the session without touching the document. Returns whether a session was active.</summary>
    public bool Discard()
    {
        if (!IsActive) return false;
        End();
        return true;
    }

    private void End()
    {
        ItemId = null;
        IsBullet = false;
    }
}
