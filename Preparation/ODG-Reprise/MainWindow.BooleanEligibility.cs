// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record BooleanEligibilityWork(BooleanPreviewSession Session,
        BooleanPreviewSession.DetachedCalculation Calculation, bool Swapped, CancellationTokenSource Cancellation);
    private BooleanEligibilityWork? _booleanEligibilityRunning, _booleanEligibilityPending;
    private bool _booleanEligibilityDisposed;

    private static bool UsesDeferredBooleanEligibility(IReadOnlyList<IShape> sources)
    {
        int nodes=0;
        foreach(var source in sources)
            foreach(var shape in GroupHierarchy.Leaves(source))
            {
                // Text conversion keeps its existing UI/font-library contract.
                if(shape is ITextShape)return false;
                if(shape is ITypedPathShape path)nodes+=path.Nodes.Count;
            }
        return nodes>=256;
    }

    private bool DeferredBooleanCanApply(BooleanPreviewSession session,BooleanOperation operation,bool swapped)
    {
        InteractionPerformance.Count("BooleanPreview.DeferredEligibilityRead");
        if(session.Calculation.TryGet(operation,swapped,out var result,out var refused))
            return !refused&&result?.CanApply==true;
        if(_booleanEligibilityDisposed)return false;
        if(_booleanEligibilityRunning is { } running&&ReferenceEquals(running.Session,session)&&running.Swapped==swapped)return false;
        if(_booleanEligibilityPending is { } pending&&ReferenceEquals(pending.Session,session)&&pending.Swapped==swapped)return false;
        _booleanEligibilityPending?.Cancellation.Cancel();_booleanEligibilityPending?.Cancellation.Dispose();
        var work=new BooleanEligibilityWork(session,session.Calculation,swapped,new CancellationTokenSource());
        if(_booleanEligibilityRunning!=null)
        {
            _booleanEligibilityRunning.Cancellation.Cancel();_booleanEligibilityPending=work;
        }
        else StartBooleanEligibility(work);
        return false;
    }

    private void StartBooleanEligibility(BooleanEligibilityWork work)
    {
        _booleanEligibilityRunning=work;
        var owner=new WeakReference<MainWindow>(this);
        var calculation=work.Calculation;var swapped=work.Swapped;var cancellation=work.Cancellation;var token=cancellation.Token;
        // Do not capture work/session/window: only the detached calculation is
        // used off-thread. One native call at a time; cancellation between calls.
        _=Task.Run(()=>
        {
            foreach(var operation in Enum.GetValues<BooleanOperation>())
            {
                if(token.IsCancellationRequested)break;
                try {calculation.Calculate(operation,swapped,_=>throw new BooleanGeometryException("Conversion texte indisponible."),token);}
                catch(BooleanGeometryException) { }
                catch(OperationCanceledException) {break;}
            }
        }).ContinueWith(task=>
        {
            // Keep an unexpected worker failure from automatically scheduling an
            // endless retry on CanExecuteChanged. Geometry edits create a new session.
            if(task.Exception is { } error){calculation.Fail(error);System.Diagnostics.Trace.TraceError("Boolean eligibility: {0}",error);}
            Dispatcher.UIThread.Post(()=>
            {
                if(owner.TryGetTarget(out var window))window.CompleteBooleanEligibility();
                else cancellation.Dispose();
            },DispatcherPriority.Background);
        },TaskScheduler.Default);
    }

    private void CompleteBooleanEligibility()
    {
        var finished=_booleanEligibilityRunning;_booleanEligibilityRunning=null;
        finished?.Cancellation.Dispose();
        if(_booleanEligibilityDisposed)return;
        var pending=_booleanEligibilityPending;_booleanEligibilityPending=null;
        if(pending!=null)
        {
            if(ReferenceEquals(pending.Session,_booleanEligibility)&&pending.Session.IsCurrent())StartBooleanEligibility(pending);
            else pending.Cancellation.Dispose();
        }
        if(finished!=null&&ReferenceEquals(finished.Session,_booleanEligibility)&&finished.Session.IsCurrent())
            foreach(var operation in Enum.GetValues<BooleanOperation>())
                (UiCommands.FindCommand("path.boolean."+operation.ToString().ToLowerInvariant()) as UiCommand)?.RaiseCanExecuteChanged();
    }

    private void DisposeBooleanEligibility()
    {
        _booleanEligibilityDisposed=true;
        _booleanEligibilityRunning?.Cancellation.Cancel();
        _booleanEligibilityPending?.Cancellation.Cancel();_booleanEligibilityPending?.Cancellation.Dispose();
        _booleanEligibilityPending=null;_booleanEligibility=null;
    }

    private void InvalidateBooleanEligibilitySelection()
    {
        var sources=_selectionService.GetSelectedShapes();
        bool Current(BooleanEligibilityWork work)=>sources.Count==2&&
            ReferenceEquals(work.Session.A(false),sources[0])&&ReferenceEquals(work.Session.B(false),sources[1])&&work.Session.IsCurrent();
        if(_booleanEligibilityRunning is { } running&&!Current(running))running.Cancellation.Cancel();
        if(_booleanEligibilityPending is { } pending&&!Current(pending))
        {pending.Cancellation.Cancel();pending.Cancellation.Dispose();_booleanEligibilityPending=null;}
    }

    private void SuspendBooleanEligibility()
    {
        _booleanEligibilityRunning?.Cancellation.Cancel();
        _booleanEligibilityPending?.Cancellation.Cancel();_booleanEligibilityPending?.Cancellation.Dispose();
        _booleanEligibilityPending=null;_booleanEligibility=null;
    }
}
