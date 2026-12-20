// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 LeSireDeGrave (Pinel S.)
// Extracted/adapted for OpenDarkLivery, 2026-11-19. See Docs/ODL-PROVENANCE.json.
using System;
namespace OpenDarkLivery.Core;
public sealed class UndoableAction : ICommand
{
    private readonly Action _redo;
    private readonly Action _undo;
    public UndoableAction(string name, Action undo, Action redo)
    {
        Name = name; _undo = undo; _redo = redo;
    }
    public string Name { get; }
    public void Execute() => _redo();
    public void Undo() => _undo();
}
