using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate.ViewModels;

public sealed class ActiveLayerIndicatorState
{
    public string Name { get; private set; } = string.Empty;
    public string Color { get; private set; } = "#00000000";

    public void Refresh(ILayer layer)
    {
        Name = layer.Name;
        Color = layer.Color;
    }
}
