using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public sealed class CascadeShadowFeature : ScriptableRendererFeature
{
    [SerializeField] private CascadeShadowSettings settings = new();

    private CascadeShadowPass _shadowPass;

    public override void Create()
    {
        settings ??= new CascadeShadowSettings();
        settings.Validate();

        _shadowPass = new CascadeShadowPass(
            null,
            settings.shadowAtlasResolution,
            settings.shadowDistance,
            settings.CascadeSplits)
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingShadows
        };
    }

    public override void AddRenderPasses(
        ScriptableRenderer renderer,
        ref RenderingData renderingData)
    {
        int mainLightIndex = renderingData.lightData.mainLightIndex;
        if (_shadowPass == null || mainLightIndex < 0)
            return;

        VisibleLight visibleLight = renderingData.lightData.visibleLights[mainLightIndex];
        if (visibleLight.light == null || visibleLight.lightType != LightType.Directional)
            return;

        // Supply the current camera's main directional light and validated cascade settings.
        settings.Validate();
        _shadowPass.Setup(
            visibleLight.light,
            settings.shadowAtlasResolution,
            settings.shadowDistance,
            settings.CascadeSplits);
        renderer.EnqueuePass(_shadowPass);
    }

    private void OnValidate()
    {
        settings?.Validate();
    }

    [Serializable]
    private sealed class CascadeShadowSettings
    {
        [Range(512, 8192)] public int shadowAtlasResolution = 2048;
        [Min(0.1f)] public float shadowDistance = 100.0f;
        [Range(0.01f, 0.97f)] public float firstCascadeSplit = 0.067f;
        [Range(0.02f, 0.98f)] public float secondCascadeSplit = 0.2f;
        [Range(0.03f, 0.99f)] public float thirdCascadeSplit = 0.467f;

        public Vector3 CascadeSplits => new(
            firstCascadeSplit,
            secondCascadeSplit,
            thirdCascadeSplit);

        public void Validate()
        {
            // Four atlas tiles require an even resolution and strictly increasing splits.
            shadowAtlasResolution = Mathf.Clamp(shadowAtlasResolution, 512, 8192);
            shadowAtlasResolution -= shadowAtlasResolution % 2;
            shadowDistance = Mathf.Max(0.1f, shadowDistance);
            firstCascadeSplit = Mathf.Clamp(firstCascadeSplit, 0.01f, 0.97f);
            secondCascadeSplit = Mathf.Clamp(
                secondCascadeSplit,
                firstCascadeSplit + 0.01f,
                0.98f);
            thirdCascadeSplit = Mathf.Clamp(
                thirdCascadeSplit,
                secondCascadeSplit + 0.01f,
                0.99f);
        }
    }
}
