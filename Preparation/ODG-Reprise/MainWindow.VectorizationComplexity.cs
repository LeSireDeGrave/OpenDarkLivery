// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private VectorizationComplexity? _vectorComplexity;
    private VectorizationMetrics? _vectorFailureMetrics;
    private bool _vectorCropping;
    private void RefreshVectorizationComplexity(VectorizationMetrics? failure=null)
    {
        if(_vectorSession==null||_vectorPalette==null)return;
        if(failure!=null)_vectorFailureMetrics=failure;
        _vectorComplexity=VectorizationComplexity.Evaluate(_vectorSession.Snapshot,_vectorSession.WorldPlacement,
            _vectorAutoProposal?.Options??_vectorPalette.Options,_vectorAutoProposal?.Result??_vectorResult,_vectorAutoProposal==null?_vectorFailureMetrics:null);
        var c=_vectorComplexity;
        _vectorPalette.Dimensions.Text=string.Format(VectorText("UsefulDimensions"),c.UsefulWidth,c.UsefulHeight,c.WidthMm,c.HeightMm,c.WorkingWidth,c.WorkingHeight,c.UsefulAreaMm2);
        var advisory=c.Level!=VectorizationComplexityLevel.Reasonable||c.Fragmented;
        _vectorPalette.ComplexityPanel.IsVisible=!_vectorPalette.UsesAdvancedParameters&&!_vectorCropping&&advisory;
        _vectorPalette.ComplexityText.Text=(c.Level==VectorizationComplexityLevel.Reasonable?"":VectorText(c.Level==VectorizationComplexityLevel.CropRecommended?"CropRecommended":"Heavy")+"\n")+
            (c.Fragmented?VectorText("Fragmented")+"\n":"")+(c.Estimated?VectorText("ComplexityEstimated"):string.Format(VectorText("ComplexityMeasured"),c.Regions,c.Nodes));
        _vectorPalette.CropActions.IsVisible=_vectorCropping;
        _vectorPalette.Crop.IsVisible=!_vectorPalette.UsesAdvancedParameters;
        _vectorPalette.Crop.IsEnabled=!_vectorPalette.UsesAdvancedParameters&&!_vectorCropping&&_vectorSession.IsCurrent()&&CanImageCrop();
        _vectorPalette.Continue.IsEnabled=!_vectorCropping&&!_vectorBusy&&_vectorResult?.HasOutput==true&&_vectorPalette.HasValidOptions;
        _vectorPalette.CropApply.IsEnabled=_vectorCropping;
        _vectorPalette.CropCancel.IsEnabled=_vectorCropping;
        if(_vectorCropping)RefreshVectorizationCropInfo();
    }
    private void BeginVectorizationCrop()
    {
        if(_vectorPalette?.UsesAdvancedParameters==true||_vectorSession?.IsCurrent()!=true||!CanImageCrop())return;
        ClearVectorizationTiming();
        ClearVectorizationAuto();
        CancelVectorizationDetail();
        _vectorGeneration++;_vectorCancellation?.Cancel();_vectorDelayCancellation?.Cancel();_vectorBusy=false;_vectorResult=null;
        _vectorCropping=true;
        BeginImageCrop();
        _cropFrame=_vectorSession.Snapshot.Crop??_cropFrame;
        _vectorPalette!.SetImages(null,null);_vectorPalette.Status.Text=VectorText("CropHint");
        RefreshVectorization();DrawImageCrop();_vectorPalette.CropApply.BringIntoView();
    }
    private bool TryApplyVectorizationCrop()
    {
        if(!_vectorCropping)return false;
        if(_vectorSession?.IsCurrent()!=true||_cropFrame==null)return true;
        try{_vectorSession.Snapshot.SetCrop(_cropFrame);}
        catch(ArgumentException){_vectorPalette!.Status.Text=ImageText("EmptyCrop");return true;}
        _vectorWorkspace?.Diagnostics?.End("replaced-after-crop");
        _vectorWorkspace=new(_vectorSession.Snapshot,_vectorSession.Placement,_vectorSession.WorldPlacement,ExperimentalVectorCore,_vectorCoreProfile??VectorCoreExperimentalProfiles.Existing);
        _vectorCropping=false;CancelImageCrop();_vectorPalette!.ClearOriginal();QueueVectorization();return true;
    }
    private void VectorizationCropCancelled()
    {
        if(!_vectorCropping)return;
        _vectorCropping=false;
        if(_vectorSession!=null)QueueVectorization();
    }
    private void RefreshVectorizationCropInfo()
    {
        if(!_vectorCropping||_vectorSession==null||_cropFrame==null)return;
        var image=(ImageShape)_vectorSession.Snapshot.Clone();
        try{image.SetCrop(_cropFrame);}
        catch(ArgumentException){return;}
        var c=VectorizationComplexity.Evaluate(image,_vectorSession.WorldPlacement,_vectorPalette!.Options);
        _vectorPalette.Dimensions.Text=string.Format(VectorText("UsefulDimensions"),c.UsefulWidth,c.UsefulHeight,c.WidthMm,c.HeightMm,c.WorkingWidth,c.WorkingHeight,c.UsefulAreaMm2)+
            "\n"+string.Format(VectorText("CropEffect"),100d*c.UsefulWidth*c.UsefulHeight/((double)image.Pixels.Width*image.Pixels.Height));
    }
}
