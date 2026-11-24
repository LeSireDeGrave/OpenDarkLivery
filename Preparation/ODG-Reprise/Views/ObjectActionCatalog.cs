// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate.Views;

/// <summary>One command instance per action, shared by the contextual toolbar and Object menu.</summary>
public static class ObjectActionCatalog
{
    public static IReadOnlyList<ShellAction> Create(ShapeArrangementCommand arrange,
        Action<ObjectZOrder> order, Func<ObjectZOrder, bool> canOrder)
    {
        var actions = new List<ShellAction>();
        foreach (var (operation, label, icon) in new[]
        {
            (ObjectZOrder.Back, "Arrière-plan", "z-back"), (ObjectZOrder.Lower, "Descendre d’un niveau", "z-lower"),
            (ObjectZOrder.Raise, "Monter d’un niveau", "z-raise"), (ObjectZOrder.Front, "Premier plan", "z-front")
        })
            actions.Add(new("object.order." + operation, label, icon, "order",
                new UiCommand(() => { if (canOrder(operation)) order(operation); }, () => canOrder(operation))));
        foreach (var (operation, label, icon) in new[]
        {
            (ShapeArrangementOperation.AlignLeft, "Gauche", "align-left"),
            (ShapeArrangementOperation.AlignHorizontalCenter, "Centre horizontal", "align-center"),
            (ShapeArrangementOperation.AlignRight, "Droite", "align-right"),
            (ShapeArrangementOperation.AlignTop, "Haut", "align-top"),
            (ShapeArrangementOperation.AlignVerticalCenter, "Centre vertical", "align-middle"),
            (ShapeArrangementOperation.AlignBottom, "Bas", "align-bottom"),
            (ShapeArrangementOperation.DistributeHorizontalCenters, "Distribution horizontale", "distribute-h"),
            (ShapeArrangementOperation.DistributeVerticalCenters, "Distribution verticale", "distribute-v"),
            (ShapeArrangementOperation.DistributeHorizontalSpacing, "Espacement horizontal", "spacing-h"),
            (ShapeArrangementOperation.DistributeVerticalSpacing, "Espacement vertical", "spacing-v")
        })
            actions.Add(new("object.arrange." + operation, label, icon,
                ShapeAlignmentService.IsDistribution(operation) ? "distribution" : "align",
                new UiCommand(() => arrange.Execute(operation), () => arrange.CanExecute(operation))));
        return actions;
    }

    public static void Populate(MenuItem menu, IEnumerable<ShellAction> actions, string group)
    {
        menu.Items.Clear();
        foreach (var action in actions.Where(a => a.Group == group))
            menu.Items.Add(new MenuItem { Header = action.Label, Icon = new OpenDarkIcon { Key = action.Icon }, Command = action.Command });
    }
}
