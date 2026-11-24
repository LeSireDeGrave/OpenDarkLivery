// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;
using OpenDarkLivery.Candidate.ViewModels;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private CancellationTokenSource? _vectorAutoCancellation;
    private VectorizationAutoProposal? _vectorAutoProposal;
    private bool _vectorAutoActive;
    private void InitializeVectorizationAuto()
    {
        UiCommands.Register("image.vectorize.optimize",new UiCommand(()=>_ = OptimizeVectorizationAsync(),()=>
            _vectorWorkspace?.ExperimentalVectorCore!=true&&_vectorSession?.IsCurrent()==true&&!_vectorApplying&&!_vectorCropping&&_vectorPalette!.HasValidOptions&&_vectorPalette.AutoProfile.SelectedIndex is >=0 and <=2&&
            !(_vectorAutoActive&&_vectorBusy)&&!OperationPaletteDecisionPending));
        UiCommands.Register("image.vectorize.optimize.apply",new UiCommand(ApplyVectorizationAuto,()=>
            _vectorAutoActive&&!_vectorBusy&&_vectorAutoProposal!=null&&_vectorSession?.IsCurrent()==true&&!OperationPaletteDecisionPending));
        UiCommands.Register("image.vectorize.optimize.cancel",new UiCommand(()=>{if(_vectorAutoActive){ClearVectorizationAuto();QueueVectorization();}},()=>
            _vectorAutoActive&&_vectorSession!=null&&!OperationPaletteDecisionPending));
        _vectorPalette!.AutoOptimize.Command=UiCommands.FindCommand("image.vectorize.optimize");
        _vectorPalette.AutoApply.Command=UiCommands.FindCommand("image.vectorize.optimize.apply");
        _vectorPalette.AutoCancel.Command=UiCommands.FindCommand("image.vectorize.optimize.cancel");
        _vectorPalette.AutoProfile.SelectionChanged+=(_,_)=>
        {
            if(_vectorAutoActive){ClearVectorizationAuto();QueueVectorization();}
        };
    }
    private void ClearVectorizationAuto()
    {
        _vectorAutoCancellation?.Cancel();_vectorAutoCancellation=null;
        _vectorAutoProposal=null;_vectorAutoActive=false;
        if(_vectorPalette==null)return;
        _vectorPalette.AutoSummary.IsVisible=_vectorPalette.AutoApply.IsVisible=_vectorPalette.AutoCancel.IsVisible=false;
        _vectorPalette.AutoSummary.Text="";
    }
    private async Task OptimizeVectorizationAsync()
    {
        if(UiCommands.FindCommand("image.vectorize.optimize")?.CanExecute(null)!=true)return;
        var session=_vectorSession!;var workspace=_vectorWorkspace!;var options=_vectorPalette!.Options;
        var profile=(VectorizationAutoProfile)_vectorPalette.AutoProfile.SelectedIndex;
        ClearVectorizationAuto();CancelVectorizationDetail();
        _vectorGeneration++;var generation=_vectorGeneration;
        StartVectorizationTiming();
        _vectorCancellation?.Cancel();_vectorDelayCancellation?.Cancel();_vectorResult=null;
        _vectorAutoActive=true;_vectorBusy=true;_vectorPreviewState=Views.VectorizationPreviewState.Calculating;
        _vectorPalette.AutoSummary.IsVisible=true;
        _vectorPalette.AutoSummary.Text="Recherche bornée… Les réglages manuels restent inchangés.";
        var cancellation=new CancellationTokenSource();_vectorAutoCancellation=cancellation;
        RefreshVectorization();var entered=false;
        bool Current()=>generation==_vectorGeneration&&ReferenceEquals(session,_vectorSession)&&session.IsCurrent()&&
            _vectorAutoActive&&_vectorPalette.Options==options&&_vectorPalette.AutoProfile.SelectedIndex==(int)profile;
        try
        {
            await _vectorWorkGate.WaitAsync(cancellation.Token);entered=true;
            if(!Current())return;
            var parent=session.WorldPlacement*session.Placement.Inverse();
            var search=await Task.Run(()=>VectorizationAutoOptimizer.Search(workspace,parent,options,profile,cancellation.Token,(number,candidate)=>
            {
                TraceVectorization(generation,"auto candidate "+number);
                Dispatcher.UIThread.Post(()=>
                {
                    if(Current()&&_vectorBusy&&_vectorAutoProposal==null)_vectorPalette.AutoSummary.Text=$"Recherche : candidat {number}/{VectorizationAutoOptimizer.MaximumCandidates} — travail {candidate.WorkPercent} %. Réglages manuels inchangés.";
                });
            },stageProgress:message=>Dispatcher.UIThread.Post(()=>
            {
                if(Current()&&_vectorBusy&&_vectorAutoProposal==null)_vectorPalette.AutoSummary.Text=message;
            })),cancellation.Token);
            if(!Current())return;
            // Publish the proposal through the current comparison camera once,
            // rather than replacing it first with the optimizer's small metric
            // preview and refining it again after publication.
            var pixels=_vectorPalette.DisplayPixels;
            var display=await Task.Run(()=>(
                original:VectorizationPreview.Render(workspace.Snapshot,null,true,parent,cancellation.Token,null,pixels.Width,pixels.Height),
                result:search.Proposal is{} proposed?VectorizationPreview.Render(workspace.Snapshot,null,false,parent,cancellation.Token,proposed.Result.Geometry,pixels.Width,pixels.Height):null),cancellation.Token);
            if(!Current())return;
            TraceVectorization(generation,"auto UI publication begin");
            _vectorAutoProposal=search.Proposal;
            _vectorPalette.SetImages(display.original,display.result);
            if(search.Proposal is {} proposal)
            {
                _vectorPreviewState=Views.VectorizationPreviewState.Ready;
                _vectorPalette.AutoSummary.Text=AutoProposalText(proposal,options);
                _vectorPalette.Status.Text=$"Proposition : {proposal.Result.Regions} régions, {proposal.Result.Nodes} nœuds. Appliquez les réglages pour l’accepter.";
            }
            else
            {
                _vectorPreviewState=Views.VectorizationPreviewState.Error;
                _vectorPreviewError=VectorizationAutoOptimizer.NoResult;
                _vectorPalette.AutoSummary.Text=VectorizationAutoOptimizer.NoResult+"\n"+search.Reason+
                    "\nCadrez une zone plus petite, simplifiez la source, réduisez explicitement la résolution de travail ou conservez l’image raster.";
                _vectorPalette.Status.Text=_vectorPalette.AutoSummary.Text;
            }
            TraceVectorization(generation,"auto UI publication end");
        }
        catch(OperationCanceledException){TraceVectorization(generation,"auto cancellation observed");}
        catch(Exception ex)
        {
            if(Current())
            {
                _vectorPreviewState=Views.VectorizationPreviewState.Error;_vectorPreviewError=ex.Message;
                _vectorPalette.AutoSummary.Text=VectorizationAutoOptimizer.NoResult+"\n"+ex.Message;
            }
        }
        finally
        {
            if(ReferenceEquals(_vectorAutoCancellation,cancellation))_vectorAutoCancellation=null;
            cancellation.Dispose();if(entered)_vectorWorkGate.Release();
            if(generation==_vectorGeneration&&ReferenceEquals(session,_vectorSession)&&_vectorAutoActive)
            {
                _vectorBusy=false;
                if(!session.IsCurrent())
                {
                    // Follow the existing source-change policy; no diagnostic code
                    // may read pixels that have become unavailable in the meantime.
                    CancelVectorization();
                }
                else
                {
                    RefreshVectorization();
                    if(_vectorAutoProposal!=null){_ =RenderVectorizationDetailAsync();CompleteVectorizationTiming(generation,session);}
                    else ClearVectorizationTiming();
                }
            }
        }
    }
    private static string AutoProposalText(VectorizationAutoProposal proposal,VectorizationOptions original)
    {
        var p=proposal.Options;var r=proposal.Result;
        return $"Proposition ({proposal.Attempts} candidat(s)) — réglages manuels inchangés.\n"+
            (p.Mode==VectorizationMode.Monochrome?$"Seuil : {p.Threshold}. ":$"Couleurs : {p.Colors}. ")+
            $"Lissage : {p.Smoothing:0.##} ; aire minimale : {p.MinimumAreaPixels} px ; simplification : {p.ToleranceMm:0.###} mm.\n"+
            $"Débruitage : {p.DenoisePasses} ; regroupement : {p.MergeAreaPixels} px ; travail : {p.WorkPercent} % (initial : {original.WorkPercent} %).\n"+
            (p.WorkPercent<original.WorkPercent?"Résolution de travail RÉDUITE : les détails plus fins peuvent disparaître.\n":"Résolution de travail conservée.\n")+
            $"Calculés : {r.Regions} régions, {r.Contours} contours, {r.Nodes} nœuds ; {r.RemovedRegions} régions filtrées.\n"+
            $"Écart moyen d’aperçu estimé : {proposal.PreviewDifference:P1} ; pixels filtrés : {proposal.RemovedFraction:P1}.\n"+
            "Pertes possibles : petites régions, texture, détails fins, nuances et angles. Cette estimation ne garantit pas la fidélité d’une photographie.\n"+
            "Appliquer les réglages ne crée aucun objet. Valider reste nécessaire pour insérer les chemins.";
    }
    private void ApplyVectorizationAuto()
    {
        if(UiCommands.FindCommand("image.vectorize.optimize.apply")?.CanExecute(null)!=true)return;
        var proposal=_vectorAutoProposal!;CancelVectorizationDetail();ClearVectorizationAuto();_vectorGeneration++;
        _vectorPalette!.SetOptions(proposal.Options,notify:false);
        _vectorResult=proposal.Result;_vectorBusy=false;_vectorPreviewState=Views.VectorizationPreviewState.Ready;
        _vectorPreviewLimit=null;_vectorPreviewError=null;_vectorFailureMetrics=null;
        _vectorPalette.Status.Text=string.Format(VectorText("Stats"),proposal.Result.Regions,proposal.Result.Contours,proposal.Result.Nodes,
            proposal.Result.RemovedRegions,proposal.Result.MaximumErrorMm)+VectorizationPreparationText(proposal.Result.Metrics!);
        RefreshVectorization();_ =RenderVectorizationDetailAsync();
    }
    private void RefreshVectorizationAuto()
    {
        if(_vectorPalette==null)return;
        foreach(var id in new[]{"image.vectorize.optimize","image.vectorize.optimize.apply","image.vectorize.optimize.cancel"})
            (UiCommands.FindCommand(id) as UiCommand)?.RaiseCanExecuteChanged();
        _vectorPalette.AutoApply.IsVisible=_vectorPalette.AutoCancel.IsVisible=_vectorAutoActive;
        _vectorPalette.AutoOptimize.IsEnabled=UiCommands.FindCommand("image.vectorize.optimize")?.CanExecute(null)==true;
        _vectorPalette.AutoApply.IsEnabled=UiCommands.FindCommand("image.vectorize.optimize.apply")?.CanExecute(null)==true;
        _vectorPalette.AutoCancel.IsEnabled=UiCommands.FindCommand("image.vectorize.optimize.cancel")?.CanExecute(null)==true;
    }
}
