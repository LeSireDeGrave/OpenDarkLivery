// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using OpenDarkLivery.Candidate.Core;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate.Views;

internal sealed partial class VectorizationPaletteControl
{
    internal readonly Expander GenericParameters=new(){Name="VectorizeGenericSection",IsExpanded=true,
        HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,IsVisible=false};
    internal readonly ComboBox GenericMode=new(){Name="VectorizeGenericMode",SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
    internal readonly ComboBox GenericAlpha=new(){Name="VectorizeGenericAlpha",SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
    internal readonly CheckBox GenericAutomaticColors=new(){Name="VectorizeGenericAutomaticColors",IsChecked=true};
    internal readonly CheckBox GenericPreserveSharpCorners=new(){Name="VectorizePreserveSharpCorners",IsChecked=false};
    internal readonly CheckBox GenericAutomaticThreshold=new(){Name="VectorizeGenericAutomaticThreshold",IsChecked=true,ContentTemplate=WindowUx.WrappedChoice};
    internal readonly CheckBox GenericHideSource=new(){Name="VectorizeGenericHideSource",IsChecked=true,ContentTemplate=WindowUx.WrappedChoice};
    internal readonly TextBox GenericBackground=new(){Name="VectorizeGenericBackground",Text="#FFFFFF",MaxLength=9,HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly TextBlock GenericSummary=new SelectableTextBlock{Name="VectorizeGenericSummary",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    internal readonly CheckBox GenericIgnoreColor=new(){Name="VectorizeGenericIgnoreColor",IsChecked=false,IsEnabled=false};
    internal readonly ComboBox GenericIgnoredColor=new(){Name="VectorizeGenericIgnoredColor",HorizontalAlignment=HorizontalAlignment.Stretch,IsVisible=false};
    private readonly StackPanel _genericColorNumber=new(){Spacing=6},_genericAlpha=new(){Spacing=6},_genericCoverage=new(){Spacing=6},_genericBackground=new(){Spacing=6};
    private readonly StackPanel _genericThreshold=new(){Spacing=6};
    private readonly Grid _genericColumns=new(){ColumnDefinitions=new("*"),RowDefinitions=new("Auto,Auto"),RowSpacing=8};
    private AdvancedImageKind? _genericDetectedKind;
    private bool IsGenericMonochrome=>GenericMode.SelectedIndex==1||GenericMode.SelectedIndex==0&&_genericDetectedKind==AdvancedImageKind.Monochrome;
    private bool ValidGenericNumber(string key,bool integer=false)=>
        (double.TryParse(Numbers[key].Text,NumberStyles.Float,Numbers[key].Culture,out var n)||double.TryParse(Numbers[key].Text,NumberStyles.Float,CultureInfo.InvariantCulture,out n))&&
        double.IsFinite(n)&&n>=Numbers[key].Minimum&&n<=Numbers[key].Maximum&&(!integer||n==Math.Truncate(n));
    private bool HasValidGenericOptions=>GenericMode.SelectedIndex is >=0 and <=2&&GenericAlpha.SelectedIndex is >=0 and <=3&&
        ValidGenericNumber("AdvancedDeviation")&&(GenericAutomaticColors.IsChecked==true||IsGenericMonochrome||ValidGenericNumber("AdvancedColors",true))&&
        (GenericAlpha.SelectedIndex!=2||ValidGenericNumber("AdvancedCoverage",true))&&
        (!IsGenericMonochrome||GenericAutomaticThreshold.IsChecked==true||ValidGenericNumber("AdvancedThreshold",true))&&
        (GenericIgnoreColor.IsChecked!=true||GenericIgnoredColor.SelectedItem is ComboBoxItem{IsEnabled:true,Tag:VectorColor})&&
        (GenericAlpha.SelectedIndex is not (1 or 3)||VectorColor.TryParse(GenericBackground.Text,out var c)&&c.A==255);
    internal AdvancedGenericOptions GenericOptions=>new()
    {
        Mode=(AdvancedImageMode)GenericMode.SelectedIndex,Alpha=(AdvancedAlphaMode)GenericAlpha.SelectedIndex,
        Colors=GenericAutomaticColors.IsChecked==true?0:(int)Sliders["AdvancedColors"].Value,
        Background=VectorColor.TryParse(GenericBackground.Text,out var background)?background:new(255,255,255),
        CoverageThreshold=(byte)Sliders["AdvancedCoverage"].Value,DeviationPixels=Sliders["AdvancedDeviation"].Value,
        PreserveSharpCorners=GenericPreserveSharpCorners.IsChecked==true,
        AutomaticThreshold=GenericAutomaticThreshold.IsChecked==true,MonochromeThreshold=(byte)Sliders["AdvancedThreshold"].Value,
        IgnoredColor=GenericIgnoreColor.IsChecked==true&&GenericIgnoredColor.SelectedItem is ComboBoxItem{Tag:VectorColor color}?color:null
    };
    private void AddGenericSettings(StackPanel body,Action<StackPanel,string,double,double,double,double> number)
    {
        TextBlock Label(string key)
        {
            var label=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
            label.Bind(TextBlock.TextProperty,new DynamicResourceExtension("Vectorize."+key));
            label.Bind(TextBlock.ForegroundProperty,new DynamicResourceExtension("PrimaryTextBrush"));return label;
        }
        void Choice(ComboBox box,string key)
        {
            var item=new ComboBoxItem{ContentTemplate=WindowUx.WrappedChoice};
            item.Bind(ContentControl.ContentProperty,new DynamicResourceExtension("Vectorize."+key));box.Items.Add(item);
        }
        GenericParameters.Classes.Add("od-panel-section");
        GenericParameters.Bind(Expander.HeaderProperty,new DynamicResourceExtension("Vectorize.GenericSettings"));
        var content=new StackPanel{Spacing=8};
        var policies=new StackPanel{Spacing=8};_genericColumns.Children.Add(content);_genericColumns.Children.Add(policies);Grid.SetRow(policies,1);
        foreach(var key in new[]{"GenericAuto","Mono","Color"})Choice(GenericMode,key);
        GenericMode.SelectedIndex=0;
        GenericMode.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("Vectorize.GenericMode"));
        // Live analysis belongs to the independent preview feedback area. Its
        // wrapping must never rearrange the parameters under the pointer.
        MarkGenericPending();
        GenericAutomaticColors.Bind(CheckBox.ContentProperty,new DynamicResourceExtension("Vectorize.GenericAutomaticColors"));
        content.Children.Add(GenericAutomaticColors);content.Children.Add(_genericColorNumber);
        number(_genericColorNumber,"AdvancedColors",1,64,6,1);
        number(content,"AdvancedDeviation",0,2,.9,.05);
        GenericPreserveSharpCorners.ContentTemplate=WindowUx.WrappedChoice;
        GenericPreserveSharpCorners.Bind(CheckBox.ContentProperty,new DynamicResourceExtension("Vectorize.PreserveSharpCorners"));
        GenericPreserveSharpCorners.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("Vectorize.PreserveSharpCorners"));
        GenericPreserveSharpCorners.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize.PreserveSharpCornersTip"));
        content.Children.Add(GenericPreserveSharpCorners);
        _genericAlpha.Children.Add(Label("GenericAlpha"));_genericAlpha.Children.Add(GenericAlpha);
        foreach(var key in new[]{"GenericAlphaPreserve","GenericAlphaComposite","GenericAlphaCoverage","GenericAlphaAuto"})Choice(GenericAlpha,key);
        GenericAlpha.SelectedIndex=(int)AdvancedAlphaMode.Auto;
        GenericAlpha.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("Vectorize.GenericAlpha"));
        _genericBackground.Children.Add(Label("GenericBackground"));_genericBackground.Children.Add(GenericBackground);
        GenericBackground.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("Vectorize.GenericBackground"));
        _genericAlpha.Children.Add(_genericBackground);number(_genericCoverage,"AdvancedCoverage",1,255,128,1);
        _genericAlpha.Children.Add(_genericCoverage);_genericAlpha.Children.Add(Label("GenericAlphaScope"));policies.Children.Add(_genericAlpha);
        GenericIgnoreColor.Bind(CheckBox.ContentProperty,new DynamicResourceExtension("Vectorize.GenericIgnoreColor"));
        GenericIgnoreColor.ContentTemplate=WindowUx.WrappedChoice;
        GenericIgnoredColor.Bind(AutomationProperties.NameProperty,new DynamicResourceExtension("Vectorize.GenericIgnoreColor"));
        policies.Children.Add(GenericIgnoreColor);policies.Children.Add(GenericIgnoredColor);
        GenericAutomaticThreshold.Bind(CheckBox.ContentProperty,new DynamicResourceExtension("Vectorize.GenericAutomaticThreshold"));
        _genericThreshold.Children.Add(GenericAutomaticThreshold);number(_genericThreshold,"AdvancedThreshold",1,255,128,1);
        policies.Children.Add(_genericThreshold);
        GenericHideSource.Bind(CheckBox.ContentProperty,new DynamicResourceExtension("Vectorize.GenericHideSource"));
        GenericHideSource.Bind(ToolTip.TipProperty,new DynamicResourceExtension("Vectorize.GenericHideSourceTip"));
        policies.Children.Add(GenericHideSource);
        GenericParameters.Content=_genericColumns;body.Children.Add(GenericParameters);
        void Change(){RefreshGenericControls();Changed();}
        GenericMode.SelectionChanged+=(_,_)=>Change();GenericAlpha.SelectionChanged+=(_,_)=>Change();
        GenericAutomaticColors.IsCheckedChanged+=(_,_)=>Change();
        GenericPreserveSharpCorners.IsCheckedChanged+=(_,_)=>Change();
        GenericAutomaticThreshold.IsCheckedChanged+=(_,_)=>Change();
        GenericIgnoreColor.IsCheckedChanged+=(_,_)=>Change();GenericIgnoredColor.SelectionChanged+=(_,_)=>Changed();
        GenericBackground.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty)Changed();};
        RefreshGenericControls();
    }
    private void RefreshGenericControls()
    {
        bool mono=IsGenericMonochrome;
        // These are existing settings, kept visible with explicit disabled
        // states so mode/analysis changes cannot rearrange the numeric rows.
        _genericColorNumber.IsVisible=true;GenericAutomaticColors.IsEnabled=!mono;
        if(Sliders.TryGetValue("AdvancedColors",out var number))
            number.IsEnabled=Numbers["AdvancedColors"].IsEnabled=!mono&&GenericAutomaticColors.IsChecked!=true;
        _genericCoverage.IsVisible=GenericAlpha.SelectedIndex==2;_genericBackground.IsVisible=GenericAlpha.SelectedIndex is 1 or 3;
        _genericCoverage.IsEnabled=GenericAlpha.SelectedIndex==2;
        _genericBackground.IsEnabled=GenericAlpha.SelectedIndex is 1 or 3;
        GenericIgnoredColor.IsVisible=GenericIgnoreColor.IsChecked==true;GenericIgnoredColor.IsEnabled=GenericIgnoreColor.IsChecked==true;
        _genericThreshold.IsVisible=mono;
        if(Sliders.TryGetValue("AdvancedThreshold",out var threshold))
            threshold.IsEnabled=Numbers["AdvancedThreshold"].IsEnabled=mono&&GenericAutomaticThreshold.IsChecked!=true;
    }
    internal void MarkGenericPending()=>GenericSummary.Text=WindowUx.Text("Vectorize.GenericPending");
    internal void ShowGenericPlan(AdvancedGenericPlan? plan)
    {
        if(plan==null)return;
        var previous=_resetting;_resetting=true;
        try
        {
            if(GenericAutomaticColors.IsChecked==true)
            {
                Sliders["AdvancedColors"].Value=plan.ChosenColors;
                Numbers["AdvancedColors"].Text=plan.ChosenColors.ToString(Numbers["AdvancedColors"].Culture);
            }
            if(GenericAutomaticThreshold.IsChecked==true)
            {
                Sliders["AdvancedThreshold"].Value=plan.ChosenMonochromeThreshold;
                Numbers["AdvancedThreshold"].Text=plan.ChosenMonochromeThreshold.ToString(Numbers["AdvancedThreshold"].Culture);
            }
            GenericSummary.Text=string.Format(WindowUx.Text("Vectorize.GenericSummary"),WindowUx.Text("Vectorize.GenericType"+plan.Kind),
                plan.SuggestedColors,plan.ChosenColors,plan.Palette.Length,plan.PartialAlphaPixels)+
                (plan.GroupedPixels==0&&Array.Exists(plan.Attempts,a=>a.Stage!="complete"&&a.GroupedPixels>0)?"\n"+WindowUx.Text("Vectorize.GenericDetailRefusedNotice"):"")+
                "\n"+WindowUx.Text("Vectorize.GenericAlphaType"+plan.AlphaKind)+
                (plan.PartialAlphaPixels>0?"\n"+(plan.EffectiveAlpha==AdvancedAlphaMode.Composite
                    ?string.Format(WindowUx.Text("Vectorize.GenericAlphaCompositionNotice"),plan.Options.Background.ToHex())
                    :plan.EffectiveAlpha==AdvancedAlphaMode.Coverage
                        ?string.Format(WindowUx.Text("Vectorize.GenericAlphaCoverageNotice"),plan.Options.CoverageThreshold):""):"")+
                (plan.IsMonochrome?"\n"+string.Format(WindowUx.Text("Vectorize.GenericThresholdSummary"),plan.ChosenMonochromeThreshold):"")+
                (plan.PaletteLimitReached?"\n"+WindowUx.Text("Vectorize.GenericPaletteLimit"):"")+
                (plan.AutomaticEdgeCoverage?"\n"+string.Format(WindowUx.Text("Vectorize.GenericEdgeCoverageNotice"),plan.EdgeAlphaPixels,plan.PartialAlphaPixels,plan.Options.CoverageThreshold,plan.DroppedAlphaPixels):"")+
                (plan.StructuralPalette?"\n"+string.Format(WindowUx.Text("Vectorize.GenericStructuralNotice"),plan.InitialSuggestedColors,plan.Palette.Length):"")+
                (plan.Attempts.Length>1?"\n"+string.Format(WindowUx.Text("Vectorize.GenericAdaptiveNotice"),plan.InitialSuggestedColors,plan.Palette.Length,plan.WorkingPercent,plan.Attempts.Length,
                    (plan.Options.DeviationPixels*100/plan.WorkingPercent).ToString("0.###",System.Globalization.CultureInfo.CurrentCulture),plan.DenoisePasses,plan.GroupingArea,plan.GroupedPixels,
                    plan.GroupingMaximumColorDistance.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture)):"");
            _genericAlpha.IsVisible=true;
            var selected=GenericIgnoredColor.SelectedItem is ComboBoxItem{Tag:VectorColor color}?(VectorColor?)color:null;
            bool selectionPresent=selected is{} oldColor&&Array.Exists(plan.Palette,c=>new VectorColor(c.R,c.G,c.B,c.A)==oldColor);
            GenericIgnoredColor.Items.Clear();int chosen=0;
            for(int i=0;i<plan.Palette.Length;i++)
            {
                var c=plan.Palette[i];var value=new VectorColor(c.R,c.G,c.B,c.A);
                GenericIgnoredColor.Items.Add(new ComboBoxItem{Content=value.ToHex(),ContentTemplate=WindowUx.WrappedChoice,Tag=value});
                // A palette change may remove the previous gray/color choice.
                // Prefer the white background then, rather than the black drawing.
                if(value==selected||!selectionPresent&&value==new VectorColor(255,255,255))chosen=i;
            }
            if(GenericIgnoreColor.IsChecked==true&&selected is{} absent&&!Array.Exists(plan.Palette,c=>new VectorColor(c.R,c.G,c.B,c.A)==absent))
            {
                GenericIgnoredColor.Items.Add(new ComboBoxItem{Content=absent.ToHex()+" — "+WindowUx.Text("Vectorize.GenericColorAbsent"),Tag=absent,IsEnabled=false});
                chosen=GenericIgnoredColor.Items.Count-1;
            }
            GenericIgnoredColor.SelectedIndex=chosen;GenericIgnoreColor.IsEnabled=plan.VisiblePixels>0;
            _genericDetectedKind=plan.Kind;RefreshGenericControls();
        }
        finally{_resetting=previous;}
    }
    internal void ResetGenericOptions(bool notify=true)
    {
        _resetting=true;
        try
        {
            GenericMode.SelectedIndex=0;GenericAutomaticColors.IsChecked=true;GenericAlpha.SelectedIndex=(int)AdvancedAlphaMode.Auto;GenericBackground.Text="#FFFFFF";
            GenericPreserveSharpCorners.IsChecked=false;
            GenericAutomaticThreshold.IsChecked=true;GenericHideSource.IsChecked=true;
            GenericIgnoreColor.IsChecked=false;GenericIgnoreColor.IsEnabled=false;GenericIgnoredColor.Items.Clear();_genericDetectedKind=null;_genericAlpha.IsVisible=true;
            Sliders["AdvancedColors"].Value=6;Sliders["AdvancedDeviation"].Value=.9;Sliders["AdvancedCoverage"].Value=128;Sliders["AdvancedThreshold"].Value=128;
            foreach(var key in new[]{"AdvancedColors","AdvancedDeviation","AdvancedCoverage","AdvancedThreshold"})
                Numbers[key].Text=Sliders[key].Value.ToString(Numbers[key].Culture);
        }
        finally{_resetting=false;}
        RefreshGenericControls();if(notify)Changed();
    }
}
