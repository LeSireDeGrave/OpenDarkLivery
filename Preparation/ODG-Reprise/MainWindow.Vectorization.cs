// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;
using OpenDarkLivery.Candidate.Views;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private VectorizationSession? _vectorSession;
    private VectorizationResult? _vectorResult;
    private VectorizationPaletteControl? _vectorPalette;
    private ContextualOperationPanel? _vectorPanel;
    private CancellationTokenSource? _vectorCancellation;
    private CancellationTokenSource? _vectorDelayCancellation;
    private long _vectorGeneration;
    private readonly SemaphoreSlim _vectorWorkGate=new(1,1);
    private VectorizationWorkspace? _vectorWorkspace;
    private AdvancedPreviewDraft? _vectorPreviewDraft;
    // Explicit process-local recipe opt-in; never persisted in a workspace/document.
    private string? _vectorCoreProfile=VectorCoreExperimentalProfiles.FromEnvironment();
    private string? _vectorDiagnosticProfile;
    internal bool ExperimentalVectorCore
    {
        get=>_vectorCoreProfile!=null;
        set
        {
            if(_vectorSession!=null)throw new InvalidOperationException("Choose the experimental engine before starting a session.");
            _vectorCoreProfile=value?VectorCoreExperimentalProfiles.Existing:null;
            _vectorDiagnosticProfile=_vectorCoreProfile;
            _vectorPalette?.SetEngineProfile(_vectorCoreProfile);
        }
    }
    private bool _vectorBusy,_vectorApplying;
    private VectorizationPreviewState _vectorPreviewState=VectorizationPreviewState.Waiting;
    private VectorizationLimit? _vectorPreviewLimit;
    private string? _vectorPreviewError;
    // Opt-in stage timestamps for isolated UI probes; no production logging.
    internal Action<long,string>? VectorizationPreviewTrace;
    private void TraceVectorization(long generation,string stage)=>VectorizationPreviewTrace?.Invoke(generation,stage);
    private CancellationTokenSource? _vectorDetailCancellation;
    private long _vectorDetailGeneration;
    private ShellAction? _vectorizeShellAction;
    private string VectorText(string key)=>CutText("Vectorize."+key);
    private bool CanVectorizeImage()
    {
        if(_vectorSession!=null||_vectorApplying||!CanImageSettings()||ImageSelection().Length!=1)return false;
        if((long)ImageSelection()[0].Pixels.Width*ImageSelection()[0].Pixels.Height>RasterVectorization.MaxPixels)return false;
        try{_ =new VectorizationSession(_viewModel!.Document,ImageSelection()[0]);return true;}
        catch(VectorizationException){return false;}
    }
    private void InitializeVectorization()
    {
        _vectorDiagnosticProfile=_vectorCoreProfile;
        // Advanced is the product default on every new window/process. Only
        // explicit process-local qualification recipes override that default.
        _vectorCoreProfile??=AdvancedGenericVectorization.Profile;
        var command=new UiCommand(BeginVectorization,CanVectorizeImage);
        UiCommands.Register("image.vectorize",command,VectorText("Title"),"image");
        UiCommands.Register("image.vectorize.apply",new UiCommand(ApplyVectorization,()=>!_vectorAutoActive&&!_vectorApplying&&_vectorSession?.IsCurrent()==true&&_vectorPalette?.HasValidOptions==true&&_vectorPreviewState==VectorizationPreviewState.Ready&&!_vectorBusy&&!_vectorCropping&&_vectorResult?.HasOutput==true&&!OperationPaletteDecisionPending));
        UiCommands.Register("image.vectorize.cancel",new UiCommand(CancelVectorization,()=>_vectorSession!=null&&!OperationPaletteDecisionPending));
        _vectorizeShellAction=new("image.vectorize",VectorText("Title"),"path","image",command);
        _vectorPalette=new(UiCommands.FindCommand("image.vectorize.apply")!,UiCommands.FindCommand("image.vectorize.cancel")!);
        _vectorPalette.SetEngineProfile(_vectorCoreProfile);
        _vectorPalette.EngineChanged+=ChangeVectorizationEngine;
        InitializeVectorizationAuto();
        _vectorPanel=new ContextualOperationPanel{Name="VectorizePalette",Child=_vectorPalette,IsVisible=false,PreferredWidth=1560,PreferredHeight=1000};
        AttachOperationPalette("VectorizePalette","Vectorize.Title",CancelVectorization,_vectorPanel);
        foreach(var (id,section) in _vectorPalette.Sections)
        {
            if(DockShell.Layout.VectorizationSections.TryGetValue(id,out var expanded))section.IsExpanded=expanded;
            section.PropertyChanged+=(_,e)=>
            {
                if(e.Property!=Expander.IsExpandedProperty)return;
                DockShell.Layout.VectorizationSections[id]=section.IsExpanded;
                _layoutSaveTimer.Stop();_layoutSaveTimer.Start();
            };
        }
        _vectorPalette.OptionsChanged+=QueueVectorization;
        _vectorPalette.DetailRequested+=()=>_ = RenderVectorizationDetailAsync();
        _vectorPalette.Crop.Click+=(_,_)=>BeginVectorizationCrop();
        _vectorPalette.CropApply.Click+=(_,_)=>ApplyImageCrop();
        _vectorPalette.CropCancel.Click+=(_,_)=>CancelImageCrop();
        var menu=new MenuItem{Name="VectorizeImageMenu",Tag="image.vectorize",Command=command};menu.Bind(MenuItem.HeaderProperty,this.GetResourceObservable("Vectorize.Title"));
        menu.Bind(ToolTip.TipProperty,this.GetResourceObservable("Vectorize.Hint"));
        this.FindControl<MenuItem>("ImageToolsMenu")!.Items.Add(menu);
        var context=CanvasViewport.FindControl<MenuItem>("VectorizeImageContextMenu")!;context.Command=command;
        context.Bind(MenuItem.HeaderProperty,this.GetResourceObservable("Vectorize.Title"));
        context.Bind(ToolTip.TipProperty,this.GetResourceObservable("Vectorize.Hint"));
        Closed+=(_,_)=>{CancelVectorization();_vectorPalette.Dispose();};
        App.LanguageChanged+=RefreshVectorization;
        Closed+=(_,_)=>App.LanguageChanged-=RefreshVectorization;
    }
    partial void ConfigureImagePaletteSections(ImagePaletteViewModel model,List<ImagePaletteSection> sections)
    {
        sections.Add(new("Vectorize","Vectorize.Title",_=>
        {
            var button=new Button{Name="ImageVectorize",Command=UiCommands.FindCommand("image.vectorize"),MinHeight=32,HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch};
            button.Bind(Button.ContentProperty,this.GetResourceObservable("Vectorize.Title"));
            button.Bind(ToolTip.TipProperty,this.GetResourceObservable("Vectorize.Hint"));return button;
        },true));
    }
    private void BeginVectorization()
    {
        if(!CanVectorizeImage())return;
        EndImagePreview(true);SetImageBeforeAfter(false);
        EndInlineTextEditing();ExitPathEditing();CancelPathCreation();EndColorTool();if(_measurement.IsActive)EndMeasurement();
        _vectorSession=new(_viewModel!.Document,ImageSelection().Single());
        _vectorPalette!.ResetGenericOptions(notify:false);
        _vectorWorkspace=new(_vectorSession.Snapshot,_vectorSession.Placement,_vectorSession.WorldPlacement,ExperimentalVectorCore,_vectorCoreProfile??VectorCoreExperimentalProfiles.Existing);_vectorPanel!.IsVisible=true;
        _vectorPalette!.Dispose();QueueVectorization();RefreshVectorization();
    }
    private void QueueVectorization()
    {
        using var parameterPerformance=InteractionPerformance.Measure("Vectorize.Parameter");
        if(_vectorSession==null)return;
        ClearVectorizationAuto();
        if(_vectorCropping){RefreshVectorizationCropInfo();return;}
        TraceVectorization(_vectorGeneration+1,"parameter received");
        if(_vectorCancellation!=null)TraceVectorization(_vectorGeneration,"cancellation requested");
        CancelVectorizationDetail();
        _vectorPreviewState=VectorizationPreviewState.Waiting;_vectorPreviewLimit=null;_vectorPreviewError=null;
        _vectorFailureMetrics=null;
        _vectorGeneration++;_vectorCancellation?.Cancel();_vectorDelayCancellation?.Cancel();_vectorResult=null;_vectorPreviewDraft=null;_vectorBusy=true;
        ClearVectorizationTiming();
        // Invalidate Apply immediately, but keep the last comparison visible.
        // Waiting/calculating live only in the permanent footer, never in the
        // image or detailed diagnostic presentation.
        if(!_vectorPalette!.HasValidOptions){_vectorPreviewState=VectorizationPreviewState.Invalid;_vectorBusy=false;_vectorPalette.SetImages(null,null);_vectorPalette.Status.Text=VectorText("Invalid");RefreshVectorization();return;}
        StartVectorizationTiming();
        var delay=new CancellationTokenSource();_vectorDelayCancellation=delay;
        _ = DebounceVectorizationAsync(_vectorGeneration,delay);RefreshVectorization();
    }
    private void ChangeVectorizationEngine()
    {
        if(_vectorPalette==null||_vectorApplying)return;
        _vectorCoreProfile=_vectorPalette.EngineProfile;
        if(_vectorSession==null){RefreshVectorization();return;}
        _vectorCancellation?.Cancel();_vectorDelayCancellation?.Cancel();
        _vectorWorkspace?.Diagnostics?.End("engine-changed");
        _vectorWorkspace=new(_vectorSession.Snapshot,_vectorSession.Placement,_vectorSession.WorldPlacement,
            ExperimentalVectorCore,_vectorCoreProfile??VectorCoreExperimentalProfiles.Existing);
        QueueVectorization();RefreshVectorization();
    }
    private async Task DebounceVectorizationAsync(long generation,CancellationTokenSource delay)
    {
        try
        {
            // Task delay also works when the UI dispatcher is pumped without a native timer loop.
            await Task.Delay(180,delay.Token);
            TraceVectorization(generation,"debounce complete");
            if(generation==_vectorGeneration&&_vectorSession!=null)await CalculateVectorizationAsync();
        }
        catch(OperationCanceledException){ TraceVectorization(generation,"debounce cancelled"); }
        finally{if(ReferenceEquals(_vectorDelayCancellation,delay))_vectorDelayCancellation=null;delay.Dispose();}
    }
    private async Task CalculateVectorizationAsync()
    {
        var session=_vectorSession;if(session==null)return;
        var generation=_vectorGeneration;var options=_vectorPalette!.Options;
        var genericOptions=_vectorPalette.UsesGenericParameters?_vectorPalette.GenericOptions:null;
        var cancellation=new CancellationTokenSource();_vectorCancellation=cancellation;
        var originalNeeded=_vectorPalette.Original.Source==null;
        // Preserve the source bitmap while editing parameters, and render the
        // result through that same display camera. Resize/zoom updates the pair.
        var previewPixels=_vectorPalette.DisplayPixels;
        var workspace=_vectorWorkspace!;var entered=false;
        try
        {
            TraceVectorization(generation,"worker requested");
            await _vectorWorkGate.WaitAsync(cancellation.Token);entered=true;
            cancellation.Token.ThrowIfCancellationRequested();
            if(generation!=_vectorGeneration||!ReferenceEquals(session,_vectorSession))return;
            TraceVectorization(generation,"worker acquired");
            _vectorPreviewState=VectorizationPreviewState.Calculating;RefreshVectorization();
            // Publish the source independently of the engine: a refusal must still
            // leave the comparison and all settings usable, without a blank result.
            var parentPlacement=session.WorldPlacement*session.Placement.Inverse();
            if(originalNeeded)
            {
                var original=await Task.Run(()=>
                {
                    TraceVectorization(generation,"source PNG begin");
                    var png=VectorizationPreview.Render(workspace.Snapshot,null,true,parentPlacement,cancellation.Token,null,previewPixels.Width,previewPixels.Height);
                    TraceVectorization(generation,"source PNG end");return png;
                },cancellation.Token);
                if(generation!=_vectorGeneration||!ReferenceEquals(session,_vectorSession)||!session.IsCurrent())return;
                _vectorPalette.SetImages(original,null);
            }
            if(workspace.CoreProfile==AdvancedGenericVectorization.Profile&&genericOptions!=null)
            {
                try
                {
                    var first=await Task.Run(()=>
                    {
                        TraceVectorization(generation,"provisional preview begin");
                        var draft=workspace.PreparePreview(genericOptions,cancellation.Token,previewPixels.Width,previewPixels.Height);
                        var png=VectorizationPreview.RenderDraft(workspace.Snapshot,parentPlacement,cancellation.Token,draft.Geometry,previewPixels.Width,previewPixels.Height);
                        return (Draft:draft,Png:png);
                    },cancellation.Token);
                    if(generation!=_vectorGeneration||!ReferenceEquals(session,_vectorSession)||!session.IsCurrent())return;
                    if(first.Draft.Geometry.Regions.Length>0)
                    {
                        _vectorPreviewDraft=first.Draft;_vectorPalette.SetImages(null,first.Png);
                        TraceVectorization(generation,"provisional preview published");RefreshVectorization();
                    }
                }
                catch(VectorizationException){TraceVectorization(generation,"provisional preview unavailable");}
            }
            var computed=await Task.Run(()=>
            {
                TraceVectorization(generation,"geometry begin");
                var result=workspace.Calculate(options,cancellation.Token,genericOptions:genericOptions);
                TraceVectorization(generation,"geometry end");
                result.Metrics!.Next("preview PNG");
                TraceVectorization(generation,"result PNG begin");
                var preview=!result.HasOutput?null:VectorizationPreview.Render(workspace.Snapshot,null,false,parentPlacement,cancellation.Token,result.Geometry,previewPixels.Width,previewPixels.Height);
                TraceVectorization(generation,"result PNG end");
                result.Metrics.Next("await UI");
                return (Result:result,Preview:preview);
            },cancellation.Token);
            if(generation!=_vectorGeneration||!ReferenceEquals(session,_vectorSession)||!session.IsCurrent())return;
            TraceVectorization(generation,"UI publication begin");
            computed.Result.Metrics!.Next("UI publication");
            using var publication=InteractionPerformance.Measure("Vectorize.Publish");
            _vectorResult=computed.Result;
            if(computed.Preview!=null||_vectorPreviewDraft==null)_vectorPalette.SetImages(null,computed.Preview);
            if(computed.Result.HasOutput)_vectorPreviewDraft=null;
            using var statistics=InteractionPerformance.Measure("Vectorize.Statistics");
            _vectorPalette.Status.Text=!computed.Result.HasOutput?VectorizationEmptyText(computed.Result.Metrics!,options):
                string.Format(VectorText("Stats"),computed.Result.Regions,computed.Result.Contours,computed.Result.Nodes,computed.Result.RemovedRegions,computed.Result.MaximumErrorMm)
                +(computed.Result.SimplificationLimited?"\n"+VectorText("TopologyKept"):"");
            _vectorPalette.Status.Text+=VectorizationPreparationText(computed.Result.Metrics!);
            if(workspace.ExperimentalVectorCore)_vectorPalette.Status.Text=
                $"VectorCore VC-005B / {workspace.CoreProfile} — {computed.Result.Regions} objets, {computed.Result.Contours} contours, {computed.Result.Nodes} nœuds.\n"
                +(VectorCoreExperimentalProfiles.IsMini(workspace.CoreProfile)?"QP5B · sRGB · alpha 128 sans fond · palette mini · "+(workspace.CoreProfile==VectorCoreExperimentalProfiles.MiniAdvanced?"Bézier 0,9 grille":"Exact 0 grille") : "Couleurs exactes, sans lissage")
                +" ; certificat limité au graphe de pixels, projection et édition non certifiées.";
            if(workspace.CoreProfile==VectorCoreExperimentalProfiles.MiniAdvanced&&workspace.LastCoreCall?.Output is {} advanced)
                _vectorPalette.Status.Text=string.Format(VectorText("AdvancedStats"),computed.Result.Regions,computed.Result.Contours,computed.Result.Nodes,
                    advanced.CoreFitting.Segments.Length,advanced.CoreFitting.Segments.Count(s=>s.Kind==OpenDark.VectorCore.Fitting.FittedKind.Cubic))+
                    "\n"+VectorText("AdvancedEvidence");
            if(workspace.CoreProfile==AdvancedGenericVectorization.Profile)
            {
                _vectorPalette.ShowGenericPlan(workspace.LastGenericPlan);
                var fit=workspace.LastCoreCall!.Output!.CoreFitting;
                _vectorPalette.Status.Text=string.Format(VectorText("AdvancedStats"),computed.Result.Regions,computed.Result.Contours,computed.Result.Nodes,
                    fit.Segments.Length,fit.Segments.Count(s=>s.Kind==OpenDark.VectorCore.Fitting.FittedKind.Cubic))+
                    "\n"+VectorText("AdvancedEvidence");
            }
            if(workspace.CoreProfile==AdvancedCompactVectorization.Profile)
            {
                _vectorPalette.ShowGenericPlan(workspace.LastGenericPlan);
                _vectorPalette.Status.Text=string.Format(VectorText("CompactStats"),computed.Result.Regions,computed.Result.Contours,computed.Result.Nodes);
            }
            computed.Result.Metrics!.Finish();
            _vectorPreviewState=computed.Result.HasOutput?VectorizationPreviewState.Ready:VectorizationPreviewState.Empty;
            TraceVectorization(generation,"UI publication end");
            _ = RenderVectorizationDetailAsync();
        }
        catch(OperationCanceledException) { TraceVectorization(generation,"cancellation observed"); }
        catch(Exception ex)
        {
            if(generation==_vectorGeneration&&ReferenceEquals(session,_vectorSession))
            {
                _vectorPreviewLimit=(ex as VectorizationException)?.Limit;
                _vectorPreviewState=_vectorPreviewLimit!=null?VectorizationPreviewState.ComplexityLimit:VectorizationPreviewState.Error;
                var message=ex.Message;
                if(workspace.LastGenericPlan?.Options.PreserveSharpCorners==true&&workspace.LastCoreCall is {Stage:"fitting"} cornerCall)
                {
                    if(cornerCall.Diagnostics.Any(d=>d.Contains("fitting/CertificateFailed",StringComparison.Ordinal)))message=VectorText("CornerCertificationFailed");
                    else if(cornerCall.Diagnostics.Any(d=>d.Contains("fitting/LimitExceeded",StringComparison.Ordinal)))message=VectorText("CornerBudgetExceeded");
                }
                _vectorPreviewError=message;_vectorResult=null;
                if(_vectorPreviewDraft==null)_vectorPalette.SetImages(null,null);
                if(AdvancedCompactVectorization.IsGeneric(workspace.CoreProfile))
                    _vectorPalette.ShowGenericPlan(_vectorPreviewDraft?.Plan??workspace.LastGenericPlan);
                TraceVectorization(generation,"calculation refused");
                _vectorPalette.Status.Text=(_vectorPreviewDraft==null?VectorText("Failed")+" ":"")+message+
                    (ex is VectorizationException{Metrics:{ } metrics}?"\n"+VectorizationMetricsText(metrics)+VectorizationPreparationText(metrics):"");
            }
            if(generation==_vectorGeneration&&ReferenceEquals(session,_vectorSession))
                RefreshVectorizationComplexity((ex as VectorizationException)?.Metrics);
        }
        finally
        {
            if(ReferenceEquals(_vectorCancellation,cancellation))_vectorCancellation=null;
            cancellation.Dispose();
            if(entered)_vectorWorkGate.Release();
            if(generation==_vectorGeneration&&ReferenceEquals(session,_vectorSession))
            {
                _vectorBusy=false;RefreshVectorization();
                if(_vectorPreviewState==VectorizationPreviewState.Ready)CompleteVectorizationTiming(generation,session);
                else ClearVectorizationTiming();
            }
        }
    }
    private string VectorizationMetricsText(VectorizationMetrics m)=>
        string.Format(VectorText("Diagnostics"),m.Width,m.Height,m.VisiblePixels,m.ForegroundPixels,m.RemovedRegions);
    private string VectorizationPreparationText(VectorizationMetrics m)=>
        (m.WorkPercent<100?"\n"+string.Format(VectorText("WorkingSize"),m.Width,m.Height,m.WorkPercent,m.SourceWidth,m.SourceHeight):"")+
        (m.GroupingUnions>0||m.FilteredPixelVisits>0?"\n"+string.Format(VectorText("PreparationStats"),m.GroupingUnions,m.FilteredPixelVisits):"")+
        (m.GroupingWorkLimited?"\n"+VectorText("GroupingLimited"):"");
    private string VectorizationEmptyText(VectorizationMetrics m,VectorizationOptions options)=>
        VectorText("Empty")+"\n"+(m.VisiblePixels==0?VectorText("EmptyTransparent"):
            m.ForegroundPixels==0?string.Format(VectorText("EmptyThreshold"),m.MinimumLuminance,m.MaximumLuminance,options.Threshold):VectorText("EmptyFiltered"))+
        "\n"+VectorizationMetricsText(m);
    private void ApplyVectorization()
    {
        using var performance=InteractionPerformance.Measure("Vectorize.Apply");
        if(_vectorAutoActive||_vectorApplying||_vectorBusy||_vectorPreviewState!=VectorizationPreviewState.Ready||_vectorSession?.IsCurrent()!=true||_vectorResult?.HasOutput!=true)return;
        if(_vectorCropping||_vectorPalette?.HasValidOptions!=true)return;
        var session=_vectorSession;var result=_vectorResult;
        if(_vectorPalette.UsesGenericParameters)result=result with{HideSourceOnApply=_vectorPalette.GenericHideSource.IsChecked==true};
        if(result.Shape!=null){CommitVectorization(session,result);return;}
        _ = MaterializeVectorizationAsync(session,result,_vectorGeneration);
    }
    private async Task MaterializeVectorizationAsync(VectorizationSession session,VectorizationResult result,long generation)
    {
        var cancellation=new CancellationTokenSource();_vectorCancellation=cancellation;
        _vectorApplying=true;RefreshVectorization();
        var entered=false;var options=_vectorPalette!.Options;var workspace=_vectorWorkspace!;
        try
        {
            await _vectorWorkGate.WaitAsync(cancellation.Token);entered=true;
            var shape=await Task.Run(()=>
            {
                using var memory=RasterMemoryBudget.Reserve(RasterVectorization.WorkspacePeak(session.Snapshot.Pixels.Width,session.Snapshot.Pixels.Height,options));
                return workspace.MeasureHost("ODG Paths materialization",()=>result.Materialize(cancellation.Token));
            },cancellation.Token);
            if(generation==_vectorGeneration&&ReferenceEquals(session,_vectorSession)&&session.IsCurrent())
                CommitVectorization(session,result with{Shape=shape});
        }
        catch(OperationCanceledException) { }
        catch(Exception ex)
        {
            if(generation==_vectorGeneration&&ReferenceEquals(session,_vectorSession))_vectorPalette!.Status.Text=VectorText("Failed")+" "+ex.Message;
        }
        finally
        {
            if(ReferenceEquals(_vectorCancellation,cancellation))_vectorCancellation=null;
            cancellation.Dispose();if(entered)_vectorWorkGate.Release();
            _vectorApplying=false;RefreshVectorization();
        }
    }
    private void CommitVectorization(VectorizationSession session,VectorizationResult result)
    {
        using var update=BeginPropertyUpdate(PropertyUpdateKind.Geometry);
        using var browser=_objectBrowser?.DeferRefresh();
        _vectorApplying=true;
        try
        {
            var name=VectorText(result.ExperimentalProfile==null?"Title":"CompactName")+" - "+session.Source.Name;
            if(result.ExperimentalProfile is{} profile)ExperimentalVectorizationMetadata.MarkTree(result.Shape!,profile,VectorText("CompactName"));
            if(name.Length>GeometryConstants.MaxShapeNameLength)name=name[..GeometryConstants.MaxShapeNameLength];
            if(char.IsHighSurrogate(name[^1]))name=name[..^1];
            result.Shape!.Name=name;
            _vectorWorkspace!.MeasureHost("ODG document transaction",()=>
            {
                session.Apply(result,shapes=>_selectionService.ReplaceSelection(shapes),VectorText("Title"));return true;
            });
            CancelVectorization(cancelSession:false);
        }
        finally{_vectorApplying=false;}
        // Layer insertion, explicit notification and history recording each
        // notify the document. Existing UI scopes publish one complete frame.
        RefreshVectorization();
    }
    private void CancelVectorization()=>CancelVectorization(true);
    private void CancelVectorization(bool cancelSession)
    {
        ClearVectorizationTiming();
        ClearVectorizationAuto();
        CancelVectorizationDetail();
        if(_vectorCropping){_vectorCropping=false;CancelImageCrop();}
        if(_vectorCancellation!=null)TraceVectorization(_vectorGeneration,"cancellation requested");
        _vectorGeneration++;_vectorDelayCancellation?.Cancel();_vectorCancellation?.Cancel();
        _vectorWorkspace?.Diagnostics?.End(cancelSession?"cancelled":"applied");
        if(cancelSession)_vectorSession?.Cancel();_vectorSession=null;_vectorWorkspace=null;_vectorResult=null;_vectorPreviewDraft=null;_vectorBusy=false;
        _vectorPreviewState=VectorizationPreviewState.Waiting;_vectorPreviewLimit=null;_vectorPreviewError=null;
        if(_vectorPanel!=null)_vectorPanel.IsVisible=false;
        // Keep the engine explicitly selected in this window for the next
        // operation. Completing/cancelling must not silently revert Advanced
        // to Historical. Process-only qualification recipes keep their scope.
        if(_vectorDiagnosticProfile!=null)_vectorCoreProfile=_vectorDiagnosticProfile;
        _vectorPalette?.SetEngineProfile(_vectorCoreProfile);
        _vectorPalette?.Dispose();RefreshVectorization();
    }
    private void CancelVectorizationDetail()
    {
        _vectorDetailGeneration++;_vectorDetailCancellation?.Cancel();
    }
    private async Task RenderVectorizationDetailAsync()
    {
        CancelVectorizationDetail();
        var session=_vectorSession;var result=_vectorAutoProposal?.Result??_vectorResult;var workspace=_vectorWorkspace;
        var geometry=result?.Geometry??_vectorPreviewDraft?.Geometry;
        bool provisional=result?.Geometry==null&&_vectorPreviewDraft!=null;
        if(session==null||geometry==null||workspace==null)return;
        var pixels=_vectorPalette!.DisplayPixels;
        if((_vectorPalette.Original.Source as Avalonia.Media.Imaging.Bitmap)?.PixelSize==pixels&&
            (_vectorPalette.Result.Source as Avalonia.Media.Imaging.Bitmap)?.PixelSize==pixels)return;
        var generation=_vectorGeneration;var detailGeneration=_vectorDetailGeneration;
        var cancellation=new CancellationTokenSource();_vectorDetailCancellation=cancellation;
        var entered=false;
        // Zoom changes the display bitmap only. Analyzed pixels, geometry and
        // the final document never depend on this bounded display resolution.
        var width=pixels.Width;var height=pixels.Height;
        try
        {
            await _vectorWorkGate.WaitAsync(cancellation.Token);entered=true;
            var pair=await Task.Run(()=>
            {
                TraceVectorization(generation,"display camera PNG begin");
                var parent=session.WorldPlacement*session.Placement.Inverse();
                var original=VectorizationPreview.Render(workspace.Snapshot,null,true,parent,cancellation.Token,null,width,height);
                var preview=provisional?VectorizationPreview.RenderDraft(workspace.Snapshot,parent,cancellation.Token,geometry,width,height):
                    VectorizationPreview.Render(workspace.Snapshot,null,false,parent,cancellation.Token,geometry,width,height);
                TraceVectorization(generation,"display camera PNG end");
                return (original,preview);
            },cancellation.Token);
            if(generation==_vectorGeneration&&detailGeneration==_vectorDetailGeneration&&ReferenceEquals(session,_vectorSession)&&session.IsCurrent())
            {
                TraceVectorization(generation,"display camera publication begin");
                _vectorPalette.SetImages(pair.original,pair.preview);
                TraceVectorization(generation,"display camera publication end");
            }
        }
        catch(OperationCanceledException){ }
        catch(Exception ex)
        {
            // The exact, already displayed preview remains available if the
            // optional higher-resolution display exceeds the memory budget.
            if(generation==_vectorGeneration&&detailGeneration==_vectorDetailGeneration&&ReferenceEquals(session,_vectorSession))
                _vectorPalette.State.Text=VectorText("DetailUnavailable")+" "+ex.Message;
        }
        finally
        {
            if(ReferenceEquals(_vectorDetailCancellation,cancellation))_vectorDetailCancellation=null;
            cancellation.Dispose();if(entered)_vectorWorkGate.Release();
        }
    }
    private void VectorizationSourceChanged()
    {
        if(!_vectorApplying && _vectorSession!=null)CancelVectorization();
        RefreshVectorization();
    }
    private void RefreshVectorization()
    {
        if(_vectorPalette==null)return;
        RefreshVectorizationAuto();
        RefreshVectorizationComplexity();
        _vectorPalette.AdvancedTreatment.IsEnabled=!_vectorApplying&&!_vectorCropping&&!_vectorAutoActive&&!OperationPaletteDecisionPending;
        _vectorPalette.GenericHideSource.IsEnabled=!_vectorApplying&&!_vectorCropping&&!OperationPaletteDecisionPending;
        _vectorPalette.Reset.IsEnabled=_vectorSession!=null&&(!_vectorPalette.UsesAdvancedParameters||_vectorPalette.UsesGenericParameters)&&!_vectorCropping&&!OperationPaletteDecisionPending;
        var engineKey=_vectorCoreProfile switch
        {
            AdvancedCompactVectorization.Profile=>"EngineOptimized",
            VectorCoreExperimentalProfiles.MiniAdvanced=>"EngineAdvanced",
            AdvancedGenericVectorization.Profile=>"EngineAdvanced",
            VectorCoreExperimentalProfiles.MiniExact=>"EngineMiniExactDiagnostic",
            VectorCoreExperimentalProfiles.Existing=>"EngineExactDiagnostic",
            _=>"EngineHistorical"
        };
        _vectorPalette.EngineStatus.Text=string.Format(VectorText(_vectorPreviewState==VectorizationPreviewState.Ready?"EngineExecuted":"EngineSelected"),VectorText(engineKey));
        if(_vectorCoreProfile==AdvancedCompactVectorization.Profile)_vectorPalette.EngineStatus.Text+="\n"+VectorText("CompactNotice");
        var state=_vectorCropping?VectorizationPreviewState.Cropping:_vectorApplying?VectorizationPreviewState.Calculating:_vectorPreviewState;
        var title=VectorText(state switch
        {
            VectorizationPreviewState.Waiting=>"Waiting",VectorizationPreviewState.Calculating=>"Calculating",
            VectorizationPreviewState.Ready=>"Ready",VectorizationPreviewState.ComplexityLimit=>"ComplexityLimit",
            VectorizationPreviewState.Error=>"Failed",VectorizationPreviewState.Invalid=>"Invalid",
            VectorizationPreviewState.Cropping=>"CropHint",_=>"EmptyTitle"
        });
        if(_vectorAutoActive&&state==VectorizationPreviewState.Ready)title="Proposition automatique — réglages non appliqués";
        if(state==VectorizationPreviewState.Ready&&_vectorPreviewElapsed is { } elapsed)
        {
            var timing=string.Format(VectorText("PreviewReadyTime"),elapsed.TotalSeconds);
            title=_vectorAutoActive?title+"\n"+timing:timing;
        }
        var message=state switch
        {
            VectorizationPreviewState.Waiting=>VectorText("WaitingHint"),
            VectorizationPreviewState.Calculating=>VectorText("CalculatingHint"),
            VectorizationPreviewState.ComplexityLimit=>_vectorPreviewLimit==VectorizationLimit.Nodes?VectorText("NodesLimitHint"):(_vectorPreviewError+"\n"+VectorText("ComplexityLimitHint")),
            VectorizationPreviewState.Error=>_vectorPreviewError+"\n"+VectorText("ErrorHint"),
            VectorizationPreviewState.Empty=>_vectorPalette.Status.Text??VectorText("EmptyTitle"),_=>""
        };
        // Existing Ready presentation keeps the comparison surface visible.
        // The actual pipeline state remains Error/ComplexityLimit and Apply
        // remains disabled: display-only geometry never becomes a final result.
        bool draftOnly=_vectorPreviewDraft!=null&&_vectorResult?.HasOutput!=true&&state is VectorizationPreviewState.Error or VectorizationPreviewState.ComplexityLimit or VectorizationPreviewState.Empty;
        _vectorPalette.SetPreviewState(draftOnly?VectorizationPreviewState.Ready:state,draftOnly?VectorText("Ready"):title,message);
        _vectorPalette.PreviewActivity.IsIndeterminate=_vectorBusy||_vectorApplying;
        RefreshVectorizationTiming();
        foreach(var id in new[]{"image.vectorize","image.vectorize.apply","image.vectorize.cancel"})
            (UiCommands.FindCommand(id) as UiCommand)?.RaiseCanExecuteChanged();
        _vectorPalette.Apply.IsEnabled=UiCommands.FindCommand("image.vectorize.apply")!.CanExecute(null);
        _vectorPalette.Cancel.IsEnabled=UiCommands.FindCommand("image.vectorize.cancel")!.CanExecute(null);
        if(UiCommands.FindCommand("image.vectorize") is { } command)ContextToolBar.RefreshCommand(command);
    }
}
