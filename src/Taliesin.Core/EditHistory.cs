namespace Taliesin.Core;

/// <summary>Undo and redo for a document, kept as whole-text snapshots.</summary>
public sealed class EditHistory
{
    private const int MaxSteps = 100;

    private readonly DocxPackage _document;
    private readonly List<byte[]> _states;
    private int _current;

    public EditHistory(DocxPackage document)
    {
        _document = document;
        _states = [document.Snapshot()];
    }

    public bool CanUndo => _current > default(int);

    public bool CanRedo => _current < _states.Count - 1;

    /// <summary>Call after a change. With <paramref name="coalesce"/> the change joins the previous step (for typing).</summary>
    public void Record(bool coalesce)
    {
        _states.RemoveRange(_current + 1, _states.Count - _current - 1);
        if (coalesce && _current > default(int))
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
        }
    }

    public bool Undo() => Move(-1);

    public bool Redo() => Move(1);

    private bool Move(int step)
    {
        var target = _current + step;
        if (target < default(int) || target >= _states.Count) return false;
        _current = target;
        _document.Restore(_states[_current], dirty: _current != default(int));
        return true;
    }
}
