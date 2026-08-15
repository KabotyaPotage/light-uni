using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public sealed class CustomShadowPass : ScriptableRenderPass
{
    public const string ShadowTextureName = "_CustomShadowMap";

    private const string PassName = "Custom Shadow Map";
    private const int DefaultResolution = 1024;
    private const int DepthBufferBits = 32;

    private static readonly int ShadowTextureId = Shader.PropertyToID(ShadowTextureName);
    private static readonly int WorldToShadowId = Shader.PropertyToID("_CustomWorldToShadow");

    private int _resolution;
    private Light _shadowLight;

    private sealed class PassData
    {
        public RendererListHandle shadowCasters;
        public Matrix4x4 viewMatrix;
        public Matrix4x4 projectionMatrix;
        public Matrix4x4 worldToShadowMatrix;
        public Matrix4x4 cameraViewMatrix;
        public Matrix4x4 cameraProjectionMatrix;
    }

    public CustomShadowPass(Light shadowLight, int resolution = DefaultResolution)
    {
        _shadowLight = shadowLight;
        _resolution = Mathf.Max(1, resolution);

        // TODO: A ScriptableRendererFeature will choose the renderPassEvent and enqueue this pass.
    }

    public void Setup(Light shadowLight)
    {
        _shadowLight = shadowLight;
    }

    public void Setup(Light shadowLight, int resolution)
    {
        _shadowLight = shadowLight;
        _resolution = Mathf.Clamp(resolution, 256, 8192);
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        // This first learning version supports one directional-light slice without cascades.
        if (_shadowLight == null || _shadowLight.type != LightType.Directional)
            return;

        UniversalRenderingData renderingData = frameData.Get<UniversalRenderingData>();
        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        UniversalLightData lightData = frameData.Get<UniversalLightData>();
        int visibleLightIndex = FindVisibleLightIndex(lightData);

        // ShadowDrawingSettings requires the light to be present in this camera's culling result.
        if (visibleLightIndex < 0)
            return;

        // Unity computes a light-space view/projection pair and its matching caster culling volume.
        bool hasValidMatrices = renderingData.cullResults
            .ComputeDirectionalShadowMatricesAndCullingPrimitives(
                visibleLightIndex,
                0,
                1,
                Vector3.zero,
                _resolution,
                _shadowLight.shadowNearPlane,
                out Matrix4x4 viewMatrix,
                out Matrix4x4 projectionMatrix,
                out _);

        if (!hasValidMatrices)
            return;

        ShadowDrawingSettings shadowDrawingSettings = new(
            renderingData.cullResults,
            visibleLightIndex);

        // A Shadowmap format creates a depth-only texture with hardware comparison support.
        RenderTextureDescriptor shadowDescriptor = new(
            _resolution,
            _resolution,
            RenderTextureFormat.Shadowmap,
            DepthBufferBits)
        {
            msaaSamples = 1
        };

        TextureHandle shadowTexture = UniversalRenderer.CreateRenderGraphTexture(
            renderGraph,
            shadowDescriptor,
            ShadowTextureName,
            true,
            FilterMode.Point,
            TextureWrapMode.Clamp);

        using var builder = renderGraph.AddRasterRenderPass<PassData>(
            PassName,
            out PassData passData);

        passData.viewMatrix = viewMatrix;
        passData.projectionMatrix = projectionMatrix;
        passData.worldToShadowMatrix = GetWorldToShadowMatrix(projectionMatrix, viewMatrix);
        passData.cameraViewMatrix = cameraData.GetViewMatrix();
        passData.cameraProjectionMatrix = cameraData.GetProjectionMatrix();
        passData.shadowCasters = renderGraph.CreateShadowRendererList(ref shadowDrawingSettings);

        builder.UseRendererList(passData.shadowCasters);
        builder.SetRenderAttachmentDepth(shadowTexture, AccessFlags.ReadWrite);
        builder.AllowGlobalStateModification(true);
        builder.SetGlobalTextureAfterPass(shadowTexture, ShadowTextureId);

        builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
        {
            // The ShadowCaster passes of visible materials write light-space depth here.
            context.cmd.SetViewProjectionMatrices(data.viewMatrix, data.projectionMatrix);
            context.cmd.DrawRendererList(data.shadowCasters);
            context.cmd.SetGlobalMatrix(WorldToShadowId, data.worldToShadowMatrix);
            context.cmd.SetViewProjectionMatrices(
                data.cameraViewMatrix,
                data.cameraProjectionMatrix);

            // TODO: Add configurable caster bias after the unfiltered depth result is verified.
            // TODO: Custom materials must eventually provide a ShadowCaster shader pass.
        });
    }

    private static Matrix4x4 GetWorldToShadowMatrix(
        Matrix4x4 projectionMatrix,
        Matrix4x4 viewMatrix)
    {
        // Match URP's shadow depth convention on platforms that use a reversed Z buffer.
        if (SystemInfo.usesReversedZBuffer)
        {
            projectionMatrix.m20 = -projectionMatrix.m20;
            projectionMatrix.m21 = -projectionMatrix.m21;
            projectionMatrix.m22 = -projectionMatrix.m22;
            projectionMatrix.m23 = -projectionMatrix.m23;
        }

        // Convert clip coordinates from [-1, 1] to shadow texture coordinates [0, 1].
        Matrix4x4 textureScaleAndBias = Matrix4x4.identity;
        textureScaleAndBias.m00 = 0.5f;
        textureScaleAndBias.m11 = 0.5f;
        textureScaleAndBias.m22 = 0.5f;
        textureScaleAndBias.m03 = 0.5f;
        textureScaleAndBias.m13 = 0.5f;
        textureScaleAndBias.m23 = 0.5f;

        return textureScaleAndBias * projectionMatrix * viewMatrix;
    }

    private int FindVisibleLightIndex(UniversalLightData lightData)
    {
        for (int i = 0; i < lightData.visibleLights.Length; i++)
        {
            if (lightData.visibleLights[i].light == _shadowLight)
                return i;
        }

        return -1;
    }
}
