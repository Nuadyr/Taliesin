namespace Taliesin.Core;

/// <summary>Undo and redo for a document, kept as whole-text snapshots.</summary>
public sealed class EditHistory
{
    private const int MaxSteps = 100;
    private const int NoState = -1;

    private readonly DocxPackage _document;
    private readonly List<byte[]> _states;
    private int _current;
    private int _savedAt;

    /// <param name="startsSaved">False for a document whose starting text is not what is on disk (a recovered or restored one), so undoing all the way back doesn't count as unchanged.</param>
    public EditHistory(DocxPackage document, bool startsSaved = true)
    {
        _document = document;
        _states = [document.Snapshot()];
        if (!startsSaved) _savedAt = NoState;
    }

    /// <summary>Call after the document is saved. Undoing or redoing back to this point counts as unchanged.</summary>
    public void MarkSaved() => _savedAt = _current;

    public bool CanUndo => _current > default(int);

    public bool CanRedo => _current < _states.Count - 1;

    /// <summary>Call after a change. With <paramref name="coalesce"/> the change joins the previous step (for typing).</summary>
    public void Record(bool coalesce)
    {
        _states.RemoveRange(_current + 1, _states.Count - _current - 1);
        if (_savedAt > _current) _savedAt = NoState;
        if (coalesce && _current > default(int) && _current != _savedAt)
        {
            _states[_current] = _document.Snapshot();
            return;
        }
        _states.Add(_document.Snapshot());
        _current++;
        if (_states.Count > MaxSteps + 1)
        {
            _states.RemoveAt(default);
            _current--;
            _savedAt--;
        }
    }

    public bool Undo() => Move(-1);

    public bool Redo() => Move(1);

    private bool Move(int step)
    {
        var target = _current + step;
        if (target < default(int) || target >= _states.Count) return false;
        _current = target;
        _document.Restore(_states[_current], dirty: _current != _savedAt);
        return true;
    }
}
