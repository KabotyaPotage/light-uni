using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

public sealed class CascadeShadowPass : ScriptableRenderPass
{
    public const string ShadowTextureName = "_CascadeShadowMap";

    private const string PassName = "Cascade Shadow Map";
    private const int CascadeCount = 4;
    private const int AtlasTileCountPerAxis = 2;
    private const int DepthBufferBits = 32;

    private static readonly int ShadowTextureId = Shader.PropertyToID(ShadowTextureName);
    private static readonly int WorldToShadowId = Shader.PropertyToID("_CascadeWorldToShadow");
    private static readonly int SplitSphere0Id = Shader.PropertyToID("_CascadeSplitSphere0");
    private static readonly int SplitSphere1Id = Shader.PropertyToID("_CascadeSplitSphere1");
    private static readonly int SplitSphere2Id = Shader.PropertyToID("_CascadeSplitSphere2");
    private static readonly int SplitSphere3Id = Shader.PropertyToID("_CascadeSplitSphere3");
    private static readonly int SplitSphereRadiiId = Shader.PropertyToID("_CascadeSplitSphereRadii");
    private static readonly int ShadowMapSizeId = Shader.PropertyToID("_CascadeShadowMapSize");

    private Light _shadowLight;
    private int _atlasResolution;
    private float _shadowDistance;
    private Vector3 _cascadeSplits;

    private sealed class PassData
    {
        public readonly RendererListHandle[] shadowCasters =
            new RendererListHandle[CascadeCount];
        public readonly Matrix4x4[] viewMatrices = new Matrix4x4[CascadeCount];
        public readonly Matrix4x4[] projectionMatrices = new Matrix4x4[CascadeCount];
        public readonly Matrix4x4[] worldToShadowMatrices = new Matrix4x4[CascadeCount];
        public readonly Rect[] viewports = new Rect[CascadeCount];
        public readonly Vector4[] splitSpheres = new Vector4[CascadeCount];

        public Matrix4x4 cameraViewMatrix;
        public Matrix4x4 cameraProjectionMatrix;
        public Vector4 splitSphereRadii;
        public Vector4 shadowMapSize;
    }

    public CascadeShadowPass(
        Light shadowLight,
        int atlasResolution,
        float shadowDistance,
        Vector3 cascadeSplits)
    {
        Setup(shadowLight, atlasResolution, shadowDistance, cascadeSplits);
    }

    public void Setup(
        Light shadowLight,
        int atlasResolution,
        float shadowDistance,
        Vector3 cascadeSplits)
    {
        _shadowLight = shadowLight;
        _atlasResolution = Mathf.Clamp(atlasResolution, 512, 8192);
        _atlasResolution -= _atlasResolution % AtlasTileCountPerAxis;
        _shadowDistance = Mathf.Max(0.1f, shadowDistance);
        _cascadeSplits = cascadeSplits;
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        if (_shadowLight == null || _shadowLight.type != LightType.Directional)
            return;

        UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
        CullContextData cullContextData = frameData.Get<CullContextData>();

        if (!cameraData.camera.TryGetCullingParameters(
                false,
                out ScriptableCullingParameters cullingParameters))
        {
            return;
        }

        // Use independent culling results so this feature cannot replace URP's shadow splits.
        cullingParameters.shadowDistance = Mathf.Min(
            _shadowDistance,
            cameraData.camera.farClipPlane);
        CullingResults cullingResults = cullContextData.Cull(ref cullingParameters);
        int visibleLightIndex = FindVisibleLightIndex(cullingResults);

        if (visibleLightIndex < 0)
            return;

        int tileResolution = _atlasResolution / AtlasTileCountPerAxis;
        Matrix4x4[] viewMatrices = new Matrix4x4[CascadeCount];
        Matrix4x4[] projectionMatrices = new Matrix4x4[CascadeCount];
        Matrix4x4[] worldToShadowMatrices = new Matrix4x4[CascadeCount];
        Vector4[] splitSpheres = new Vector4[CascadeCount];

        NativeArray<ShadowSplitData> splitBuffer = new(
            CascadeCount,
            Allocator.Temp);
        NativeArray<LightShadowCasterCullingInfo> perLightInfos = default;

        try
        {
            for (int cascadeIndex = 0; cascadeIndex < CascadeCount; cascadeIndex++)
            {
                bool hasValidMatrices = cullingResults
                    .ComputeDirectionalShadowMatricesAndCullingPrimitives(
                        visibleLightIndex,
                        cascadeIndex,
                        CascadeCount,
                        _cascadeSplits,
                        tileResolution,
                        _shadowLight.shadowNearPlane,
                        out Matrix4x4 viewMatrix,
                        out Matrix4x4 projectionMatrix,
                        out ShadowSplitData splitData);

                if (!hasValidMatrices)
                    return;

                splitData.shadowCascadeBlendCullingFactor = 1.0f;
                splitBuffer[cascadeIndex] = splitData;
                viewMatrices[cascadeIndex] = viewMatrix;
                projectionMatrices[cascadeIndex] = projectionMatrix;
                worldToShadowMatrices[cascadeIndex] = GetWorldToAtlasMatrix(
                    projectionMatrix,
                    viewMatrix,
                    cascadeIndex);
                splitSpheres[cascadeIndex] = splitData.cullingSphere;
            }

            // Cull shadow casters against all four cascade volumes.
            perLightInfos = new NativeArray<LightShadowCasterCullingInfo>(
                cullingResults.visibleLights.Length,
                Allocator.Temp);
            perLightInfos[visibleLightIndex] = new LightShadowCasterCullingInfo
            {
                splitRange = new RangeInt(0, CascadeCount),
                projectionType = BatchCullingProjectionType.Orthographic
            };

            ShadowCastersCullingInfos shadowCullingInfos = new()
            {
                splitBuffer = splitBuffer,
                perLightInfos = perLightInfos
            };
            cullContextData.CullShadowCasters(cullingResults, shadowCullingInfos);
        }
        finally
        {
            // Native temporary allocations must also be released on an early return.
            if (perLightInfos.IsCreated)
                perLightInfos.Dispose();

            if (splitBuffer.IsCreated)
                splitBuffer.Dispose();
        }

        // Store all cascades in one depth atlas with four equally sized tiles.
        RenderTextureDescriptor shadowDescriptor = new(
            _atlasResolution,
            _atlasResolution,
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

        passData.cameraViewMatrix = cameraData.GetViewMatrix();
        passData.cameraProjectionMatrix = cameraData.GetProjectionMatrix();
        passData.shadowMapSize = new Vector4(
            1.0f / _atlasResolution,
            1.0f / _atlasResolution,
            _atlasResolution,
            _atlasResolution);

        Vector4 squaredRadii = Vector4.zero;
        for (int cascadeIndex = 0; cascadeIndex < CascadeCount; cascadeIndex++)
        {
            passData.viewMatrices[cascadeIndex] = viewMatrices[cascadeIndex];
            passData.projectionMatrices[cascadeIndex] = projectionMatrices[cascadeIndex];
            passData.worldToShadowMatrices[cascadeIndex] =
                worldToShadowMatrices[cascadeIndex];
            passData.splitSpheres[cascadeIndex] = splitSpheres[cascadeIndex];
            passData.viewports[cascadeIndex] = GetAtlasViewport(
                cascadeIndex,
                tileResolution);

            squaredRadii[cascadeIndex] =
                splitSpheres[cascadeIndex].w * splitSpheres[cascadeIndex].w;

            ShadowDrawingSettings drawingSettings = new(
                cullingResults,
                visibleLightIndex)
            {
                splitIndex = cascadeIndex
            };
            passData.shadowCasters[cascadeIndex] =
                renderGraph.CreateShadowRendererList(ref drawingSettings);
            builder.UseRendererList(passData.shadowCasters[cascadeIndex]);
        }

        passData.splitSphereRadii = squaredRadii;

        builder.SetRenderAttachmentDepth(shadowTexture, AccessFlags.ReadWrite);
        builder.AllowGlobalStateModification(true);
        builder.SetGlobalTextureAfterPass(shadowTexture, ShadowTextureId);

        builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
        {
            // Render every cascade into its own atlas viewport.
            for (int cascadeIndex = 0; cascadeIndex < CascadeCount; cascadeIndex++)
            {
                context.cmd.SetViewport(data.viewports[cascadeIndex]);
                context.cmd.SetViewProjectionMatrices(
                    data.viewMatrices[cascadeIndex],
                    data.projectionMatrices[cascadeIndex]);
                context.cmd.DrawRendererList(data.shadowCasters[cascadeIndex]);
            }

            context.cmd.SetGlobalMatrixArray(
                WorldToShadowId,
                data.worldToShadowMatrices);
            context.cmd.SetGlobalVector(SplitSphere0Id, data.splitSpheres[0]);
            context.cmd.SetGlobalVector(SplitSphere1Id, data.splitSpheres[1]);
            context.cmd.SetGlobalVector(SplitSphere2Id, data.splitSpheres[2]);
            context.cmd.SetGlobalVector(SplitSphere3Id, data.splitSpheres[3]);
            context.cmd.SetGlobalVector(
                SplitSphereRadiiId,
                data.splitSphereRadii);
            context.cmd.SetGlobalVector(ShadowMapSizeId, data.shadowMapSize);

            // Restore camera matrices for passes recorded after the shadow atlas.
            context.cmd.SetViewProjectionMatrices(
                data.cameraViewMatrix,
                data.cameraProjectionMatrix);
        });
    }

    private static Rect GetAtlasViewport(int cascadeIndex, int tileResolution)
    {
        return new Rect(
            cascadeIndex % AtlasTileCountPerAxis * tileResolution,
            cascadeIndex / AtlasTileCountPerAxis * tileResolution,
            tileResolution,
            tileResolution);
    }

    private static Matrix4x4 GetWorldToAtlasMatrix(
        Matrix4x4 projectionMatrix,
        Matrix4x4 viewMatrix,
        int cascadeIndex)
    {
        // Match the platform's depth convention before mapping into texture space.
        if (SystemInfo.usesReversedZBuffer)
        {
            projectionMatrix.m20 = -projectionMatrix.m20;
            projectionMatrix.m21 = -projectionMatrix.m21;
            projectionMatrix.m22 = -projectionMatrix.m22;
            projectionMatrix.m23 = -projectionMatrix.m23;
        }

        Matrix4x4 textureScaleAndBias = Matrix4x4.identity;
        textureScaleAndBias.m00 = 0.5f;
        textureScaleAndBias.m11 = 0.5f;
        textureScaleAndBias.m22 = 0.5f;
        textureScaleAndBias.m03 = 0.5f;
        textureScaleAndBias.m13 = 0.5f;
        textureScaleAndBias.m23 = 0.5f;

        Matrix4x4 atlasTransform = Matrix4x4.identity;
        atlasTransform.m00 = 0.5f;
        atlasTransform.m11 = 0.5f;
        atlasTransform.m03 = cascadeIndex % AtlasTileCountPerAxis * 0.5f;
        atlasTransform.m13 = cascadeIndex / AtlasTileCountPerAxis * 0.5f;

        return atlasTransform * textureScaleAndBias * projectionMatrix * viewMatrix;
    }

    private int FindVisibleLightIndex(CullingResults cullingResults)
    {
        for (int index = 0; index < cullingResults.visibleLights.Length; index++)
        {
            if (cullingResults.visibleLights[index].light == _shadowLight)
                return index;
        }

        return -1;
    }
}
