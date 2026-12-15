using System.Drawing;
using System.Windows.Controls;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Profiles.Minecraft.GSI;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Layers;
using AuroraRgb.Utils;

namespace AuroraRgb.Profiles.Minecraft.Layers;

public partial class MinecraftBackgroundLayerHandlerProperties : LayerHandlerProperties2Color {

    public override void Default() {
        base.Default();

        _PrimaryColor = Color.FromArgb(200, 255, 240);
        SecondaryColor = Color.FromArgb(30, 50, 60);
        _Sequence = new KeySequence(new FreeFormObject(0, -60, 900, 300));
    }
}

public class MinecraftBackgroundLayerHandler() : LayerHandler<MinecraftBackgroundLayerHandlerProperties>("Background Layer")
{
    protected override UserControl CreateControl() {
        return new Control_MinecraftBackgroundLayer(this);
    }

    public override EffectLayer Render(IGameState gameState) {
        if (gameState is not GameStateMinecraft { World: { } world }) return EmptyLayer.Instance;
        // World time can be an absolute tick counter. Normalize before
        // evaluating the sunrise interval, including the midnight wrap.
        var time = ((world.WorldTime % 24000) + 24000) % 24000;
        var color = time switch
        {
            >= 1000 and <= 11000 => Properties.PrimaryColor,
            > 11000 and <= 14000 => ColorUtils.BlendColors(Properties.PrimaryColor,
                Properties.SecondaryColor, (time - 11000) / 3000.0),
            > 14000 and <= 22000 => Properties.SecondaryColor,
            _ => ColorUtils.BlendColors(Properties.SecondaryColor, Properties.PrimaryColor,
                ((time + 2000) % 24000) / 3000.0)
        };
        EffectLayer.Clear();
        EffectLayer.Set(Properties.Sequence, color);
        return EffectLayer;
    }
}