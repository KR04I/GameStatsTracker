using System;
using System.Collections.Generic;
using GameStatsTracker.Maps.Core;

namespace GameStatsTracker.DevTools;

/// <summary>Copy-on-write commands; failed validation never corrupts the current draft.</summary>
public sealed class EditorSession
{
    private readonly List<MapProject> _undo = [];
    private readonly List<MapProject> _redo = [];
    private MapProject? _saved;
    public MapProject? Project { get; private set; }
    public bool IsDirty => Project is not null && !ReferenceEquals(Project, _saved);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Open(MapProject project)
    {
        MapValidation.Validate(project);
        Project = project; _saved = project; _undo.Clear(); _redo.Clear();
    }

    public void Change(Action<MapProject> change)
    {
        var old = Project ?? throw new InvalidOperationException("Сначала импортируйте изображение карты.");
        var next = old.Clone();
        change(next);
        MapValidation.Validate(next);
        _undo.Add(old);
        if (_undo.Count > 80) _undo.RemoveAt(0);
        _redo.Clear(); Project = next;
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Add(Project!); Project = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
    }
    public void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add(Project!); Project = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
    }
    public void MarkSaved() => _saved = Project;
    public void MarkSaved(MapProject snapshot) => _saved = snapshot;
}
