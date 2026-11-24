// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private Stopwatch? _vectorPreviewClock;
    private DispatcherTimer? _vectorPreviewTimer;
    private TimeSpan? _vectorPreviewElapsed;

    private void StartVectorizationTiming()
    {
        ClearVectorizationTiming();
        _vectorPreviewClock=Stopwatch.StartNew();
        _vectorPreviewTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        _vectorPreviewTimer.Tick+=(_,_)=>RefreshVectorizationTiming();
        _vectorPreviewTimer.Start();
        RefreshVectorizationTiming();
    }

    private void ClearVectorizationTiming()
    {
        _vectorPreviewTimer?.Stop();_vectorPreviewTimer=null;
        _vectorPreviewClock?.Stop();_vectorPreviewClock=null;_vectorPreviewElapsed=null;
        if(_vectorPalette!=null)_vectorPalette.PreviewElapsed.Text=" ";
    }

    private void RefreshVectorizationTiming()
    {
        if(_vectorPalette==null)return;
        var calculating=_vectorPreviewClock?.IsRunning==true;
        if(!calculating){_vectorPalette.PreviewElapsed.Text=" ";return;}
        var elapsed=_vectorPreviewClock!.Elapsed;
        var clock=((long)elapsed.TotalMinutes).ToString("00",CultureInfo.CurrentCulture)+":"+
            elapsed.Seconds.ToString("00",CultureInfo.CurrentCulture)+
            CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator+(elapsed.Milliseconds/100);
        _vectorPalette.PreviewElapsed.Text=string.Format(VectorText("ElapsedTime"),clock);
    }

    private void CompleteVectorizationTiming(long generation,Core.VectorizationSession session)
    {
        // Runs after publication/layout work has yielded to the dispatcher. The
        // generation protects both the displayed result and its associated time.
        Dispatcher.UIThread.Post(()=>
        {
            if(generation!=_vectorGeneration||!ReferenceEquals(session,_vectorSession)||
                !session.IsCurrent()||_vectorPreviewState!=Views.VectorizationPreviewState.Ready||
                _vectorPreviewClock==null)return;
            _vectorPreviewClock.Stop();_vectorPreviewElapsed=_vectorPreviewClock.Elapsed;
            _vectorPreviewTimer?.Stop();_vectorPreviewTimer=null;
            RefreshVectorization();
            TraceVectorization(generation,"preview ready displayed");
        },DispatcherPriority.Background);
    }
}
