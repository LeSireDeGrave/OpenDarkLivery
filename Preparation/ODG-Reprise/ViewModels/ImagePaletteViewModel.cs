// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using ICommand=System.Windows.Input.ICommand;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.ViewModels;

internal sealed record ImageValueChange(string Key,double Value);

/// <summary>One image editing session shared by every view of a window.</summary>
internal sealed class ImagePaletteViewModel : INotifyPropertyChanged, IDisposable
{
    internal static readonly string[] ValueKeys={"Brightness","Contrast","Gamma","Saturation","LevelsBlack","LevelsMid","LevelsWhite","ThresholdValue","FadeLeft","FadeRight","FadeTop","FadeBottom","FadeLeftPixels","FadeRightPixels","FadeTopPixels","FadeBottomPixels","FadeStrength","FadeSoftness","ColorAlphaTolerance"};
    private readonly Action<string,double> _preview;
    private readonly Action _commit;
    private readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromMilliseconds(400)};
    private readonly ValueInputCommand _valueCommand;
    private object? _dragOwner;
    private ImageHistogramPreview? _histogram;
    private ImageAdjustments? _histogramAdjustments;
    private bool _disposed;
    private ImageAdjustments[] _values=Array.Empty<ImageAdjustments>();
    internal IReadOnlyList<ImageShape> Selection { get; private set; }=Array.Empty<ImageShape>();
    internal bool Compatible { get; private set; }
    internal bool BeforeAfter { get; private set; }
    internal string StatusText { get; private set; }="";
    internal int[]? HistogramBins { get; private set; }
    internal static readonly string[] BlendNames = ["Normal", "Multiplier", "Écran", "Superposition", "Assombrir", "Éclaircir",
        "Lumière douce", "Lumière dure", "Addition", "Soustraction", "Différence", "Exclusion", "Teinte", "Saturation", "Couleur", "Luminosité"];
    internal static readonly string[] BlendKeys = ["norm", "mul ", "scrn", "over", "dark", "lite", "sLit", "hLit",
        "odl.add", "odl.subtract", "diff", "smud", "odl.hue", "odl.saturation", "odl.color", "odl.luminosity"];
    internal Action<string>? SetImageBlend { get; set; }
    internal Action<string?>? SetColorAlpha { get; set; }
    internal Action? PickColorAlpha { get; set; }
    internal IReadOnlyDictionary<string,ICommand> Commands { get; }
    internal IReadOnlyDictionary<string,UiCommand> Resets { get; }
    internal ICommand ValueCommand=>_valueCommand;
    public event PropertyChangedEventHandler? PropertyChanged;

    internal ImagePaletteViewModel(MainWindowCommands commands,Action<string,double> preview,Action commit)
    {
        _preview=preview;_commit=commit;
        Commands=new Dictionary<string,ICommand>{
            ["Properties"]=commands.FindCommand("image.properties")!,
            ["Crop"]=commands.FindCommand("image.crop")!,["ResetCrop"]=commands.FindCommand("image.resetCrop")!,
            ["Grayscale"]=commands.FindCommand("image.grayscale")!,["Invert"]=commands.FindCommand("image.invert")!,
            ["Threshold"]=commands.FindCommand("image.threshold")!,["BeforeAfter"]=commands.FindCommand("image.beforeAfter")!,
            ["Reset"]=commands.FindCommand("image.reset")!};
        _valueCommand=new ValueInputCommand(this);
        Resets=ValueKeys.ToDictionary(key=>key,key=>new UiCommand(()=>
        {
            UpdateValue(new(key,Value(ImageAdjustments.Neutral,key)));FinishInput(force:true);
        },()=>CanValue(key)&&_values.Any(v=>Value(v,key)!=Value(ImageAdjustments.Neutral,key))));
        _timer.Tick+=(_,_)=>FinishInput();
    }
    internal void Refresh(IReadOnlyList<ImageShape> images,bool compatible,bool before)
    {
        if(_disposed)return;
        Selection=images;Compatible=compatible;BeforeAfter=before;
        _values=compatible?images.Select(i=>before?i.Adjustments:i.VisibleAdjustments).ToArray():Array.Empty<ImageAdjustments>();
        StatusText=_values.Distinct().Count()>1?Text("Mixed"):"";
        RefreshHistogram(compatible&&images.Count==1?images[0]:null);
        foreach(var reset in Resets.Values)reset.RaiseCanExecuteChanged();
        _valueCommand.RaiseCanExecuteChanged();Changed();
    }
    internal string SelectionText=>Compatible?(Selection.Count==1?Selection[0].Name:$"{Selection.Count} images"):Text("Selection");
    private static string Text(string key)=>Application.Current!.TryFindResource("Image."+key,out var text)?text?.ToString()??"":"";
    internal void Status(string text){StatusText=text;Changed();}
    internal double SliderValue(string key)=>Value(_values.FirstOrDefault()??ImageAdjustments.Neutral,key);
    internal decimal? NumberValue(string key)=>_values.Length>0&&_values.Select(v=>Value(v,key)).Distinct().Count()==1?(decimal)Value(_values[0],key):null;
    internal bool? Flag(string key)
    {
        bool Get(ImageAdjustments v)=>key switch{"Grayscale"=>v.IsGrayscale,"Invert"=>v.IsInverted,_=>v.ThresholdEnabled};
        return _values.Length>0&&_values.Select(Get).Distinct().Count()==1?Get(_values[0]):null;
    }
    private bool CanValue(string key)=>!_disposed&&Compatible&&ValueKeys.Contains(key)&&
        Commands["Invert"].CanExecute(null)&&(key!="ThresholdValue"||_values.All(v=>v.ThresholdEnabled));
    private static double Value(ImageAdjustments v,string key)=>key switch{
        "Brightness"=>v.Brightness,"Contrast"=>v.Contrast,"Gamma"=>v.Gamma,"Saturation"=>v.Saturation,
        "LevelsBlack"=>v.LevelsBlack,"LevelsMid"=>v.LevelsMid,"LevelsWhite"=>v.LevelsWhite,
        "FadeLeft"=>v.FadeLeft,"FadeRight"=>v.FadeRight,"FadeTop"=>v.FadeTop,"FadeBottom"=>v.FadeBottom,
        "FadeLeftPixels"=>v.FadeLeftPixels,"FadeRightPixels"=>v.FadeRightPixels,"FadeTopPixels"=>v.FadeTopPixels,"FadeBottomPixels"=>v.FadeBottomPixels,
        "FadeStrength"=>v.FadeStrength,"FadeSoftness"=>v.FadeSoftness,"ColorAlphaTolerance"=>v.ColorAlphaTolerance,_=>v.ThresholdValue};
    private void UpdateValue(ImageValueChange change)
    {
        if(!CanValue(change.Key))return;
        _preview(change.Key,change.Value);_timer.Stop();if(_dragOwner==null)_timer.Start();
    }
    internal void BeginDrag(object owner){FinishInput(force:true);_dragOwner=owner;}
    internal void EndDrag(object owner)
    {if(!ReferenceEquals(owner,_dragOwner))return;_dragOwner=null;FinishInput();}
    internal void FinishInput(bool force=false)
    {if(_disposed||!force&&_dragOwner!=null)return;_timer.Stop();_commit();}
    private void RefreshHistogram(ImageShape? image)
    {
        var source=image?.AvailablePixels;
        if(!ReferenceEquals(source,_histogram?.Source))
        {
            _histogram?.Dispose();_histogram=null;_histogramAdjustments=null;
        }
        if(source==null)
        {if(HistogramBins!=null){HistogramBins=null;Changed(nameof(HistogramBins));}return;}
        var visible=image!.VisibleAdjustments;
        if(visible==_histogramAdjustments)return;
        // Bounded, synchronous work publishes the current preview in this UI
        // event; no older background task can overwrite a newer slider state.
        _histogram??=new ImageHistogramPreview(source);
        HistogramBins=_histogram.Calculate(visible);_histogramAdjustments=visible;
        Changed(nameof(HistogramBins));
    }
    private void Changed(string? name=null)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
    public void Dispose()
    {_disposed=true;_timer.Stop();_dragOwner=null;_histogram?.Dispose();_histogram=null;_histogramAdjustments=null;HistogramBins=null;Selection=Array.Empty<ImageShape>();_values=Array.Empty<ImageAdjustments>();PropertyChanged=null;}
    private sealed class ValueInputCommand(ImagePaletteViewModel owner) : ICommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter)=>parameter is ImageValueChange change&&owner.CanValue(change.Key);
        public void Execute(object? parameter){if(parameter is ImageValueChange change)owner.UpdateValue(change);}
        internal void RaiseCanExecuteChanged()=>CanExecuteChanged?.Invoke(this,EventArgs.Empty);
    }
}
