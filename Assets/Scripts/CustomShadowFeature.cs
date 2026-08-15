using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public sealed class CustomShadowFeature : ScriptableRendererFeature
{
    [SerializeField] private CustomShadowFeatureSettings settings = new();

    private CustomShadowPass _shadowPass;

    public override void Create()
    {
        settings ??= new CustomShadowFeatureSettings();

        // The main light is assigned per camera in AddRenderPasses.
        _shadowPass = new CustomShadowPass(null, settings.shadowMapResolution)
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingShadows
        };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        int mainLightIndex = renderingData.lightData.mainLightIndex;
        if (_shadowPass == null || mainLightIndex < 0)
            return;

        VisibleLight visibleLight = renderingData.lightData.visibleLights[mainLightIndex];
        if (visibleLight.light == null || visibleLight.lightType != LightType.Directional)
            return;

        // Update the per-camera light reference, then register the shadow pass with URP.
        _shadowPass.Setup(visibleLight.light, settings.shadowMapResolution);
        renderer.EnqueuePass(_shadowPass);
    }

    [Serializable]
    private sealed class CustomShadowFeatureSettings
    {
        [Range(256, 8192)] public int shadowMapResolution = 1024;
    }
}
