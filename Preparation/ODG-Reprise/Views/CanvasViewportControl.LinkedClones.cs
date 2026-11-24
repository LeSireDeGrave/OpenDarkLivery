// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Avalonia.Controls;

namespace OpenDarkLivery.Candidate.Views;

public partial class CanvasViewportControl
{
    public void AddLinkedCloneCommand(string label, ICommand command) =>
        this.FindControl<MenuItem>("ClonesContextMenu")!.Items.Add(new MenuItem { Header = label, Command = command });
}
