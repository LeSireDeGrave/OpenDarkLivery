// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace OpenDarkLivery.Candidate.Services;

/// <summary>The application adapter; a fork supplies its own product name and storage directory.</summary>
internal sealed class CrashDiagnosticsRuntime : IDisposable
{
    internal static CrashDiagnostics? Current { get; private set; }
    private readonly CrashDiagnostics _store;
    private Dispatcher? _dispatcher;

    internal CrashDiagnosticsRuntime(CrashDiagnostics store)
    {
        _store = store;
        Current = store;
        store.Start();
        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    internal void AttachDispatcher()
    {
        if (_dispatcher != null) return;
        _dispatcher = Dispatcher.UIThread;
        _dispatcher.UnhandledException += OnDispatcher;
    }

    private void OnUnhandled(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.IsTerminating) _store.CaptureFatal(args.ExceptionObject as Exception, CrashOrigin.AppDomain);
    }
    private void OnDispatcher(object? sender, DispatcherUnhandledExceptionEventArgs args)
    {
        _store.CaptureFatal(args.Exception, CrashOrigin.Dispatcher);
        // Do not mark Handled: reporting must not resume an inconsistent application.
    }
    private void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args) =>
        _store.RecordUnobservedTask(args.Exception); // Not fatal by default; do not change Observed.

    public void Dispose()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
        TaskScheduler.UnobservedTaskException -= OnUnobserved;
        if (_dispatcher != null) _dispatcher.UnhandledException -= OnDispatcher;
        if (ReferenceEquals(Current, _store)) Current = null;
        _store.Dispose();
    }
}
