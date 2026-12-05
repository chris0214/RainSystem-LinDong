using UdonSharp;
using UnityEngine;

namespace VRCSnow
{
    /// <summary>
    /// Simple VRChat Interactable button/pedestal to switch VRCSnowSystem presets,
    /// toggle roof occlusion, or cycle local per-player quality tiers in-world.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VRCSnowPresetPedestal : UdonSharpBehaviour
    {
        public VRCSnowWeatherController weatherController;

        [Tooltip("0=Clear, 1=Light, 2=Flurries, 3=Heavy, 4=Blizzard, 5=Foggy, 6=ClearSnowyGround, 7=ToggleRoofOcclusion, 8=CycleQualityTier")]
        public int presetActionIndex = 3;

        public override void Interact()
        {
            if (weatherController == null) return;

            if (presetActionIndex == 0) weatherController.ApplyPresetClear();
            else if (presetActionIndex == 1) weatherController.ApplyPresetLightSnow();
            else if (presetActionIndex == 2) weatherController.ApplyPresetFlurries();
            else if (presetActionIndex == 3) weatherController.ApplyPresetHeavySnow();
            else if (presetActionIndex == 4) weatherController.ApplyPresetBlizzard();
            else if (presetActionIndex == 5) weatherController.ApplyPresetFoggySnow();
            else if (presetActionIndex == 6) weatherController.ApplyPresetClearSnowyGround();
            else if (presetActionIndex == 7) weatherController.ToggleRoofOcclusion();
            else if (presetActionIndex == 8) weatherController.CycleQualityTier();
        }
    }
}
