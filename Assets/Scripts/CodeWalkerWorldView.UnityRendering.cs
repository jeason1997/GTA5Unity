using System;
using System.Collections.Generic;
using CodeWalker.GameFiles;
using UnityEngine;
using UnityEngine.Rendering;
using DxVector = SharpDX.Vector3;

public sealed partial class CodeWalkerWorldView
{
    private sealed class UnityMeshEntry
    {
        public Mesh Mesh;
        public DrawableGeometry[] Geometries;
        public CodeWalker.Rendering.RenderableGeometry[] RestSurfaces;
        public bool[] Lines;
        public bool[] SkinSurfaces;
        public readonly Dictionary<uint, (CodeWalker.Rendering.Renderable Pose, CodeWalker.Rendering.RenderableGeometry[] Surfaces)> Animations = new();
        public TextureBase[] Diffuse;
        public bool[] DistanceMaps;
        public Vector4[] TreeNormals;
        public Vector4[] TreeParameters;
        public TextureBase[] DiffuseOverlay;
        public TextureBase[] TintPalette;
        public byte[] TintMode;
        public bool[] Emissive;
        public bool[] Proxies;
        public TextureBase[] NormalMaps;
        public TextureBase[] SpecularMaps;
        public Vector4[] MaterialResponse;
        public Vector3[] SpecularMasks;
        public UnityTerrainSurface[] Terrain;
        public bool[] Cutout;
        public bool[] WindDeformation;
        public byte[] WaterShaderModes;
        public UnitySurfaceKind[] SurfaceKinds;
        public bool WindGrass;
        public int LastFrame;
    }

    private readonly Dictionary<DrawableBase, UnityMeshEntry> unityMeshes = new();
#if UNITY_EDITOR
    private bool unitySkipCableShadows;
#endif
    private readonly List<DrawableBase> expiredUnityMeshes = new();
    private UnityEngine.Camera unityCamera;
    private CommandBuffer unityWorldCommands;
    private Material unityWorldMaterial;
    private MaterialPropertyBlock unitySkyProperties;
    private readonly Dictionary<CodeWalker.World.WaterQuad, Mesh> unityWaterMeshes = new();
    private MaterialPropertyBlock unityWaterProperties;
    public int UnityWaterDrawCount { get; private set; }

    private MaterialPropertyBlock unitySurfaceProperties;
    private int remainingTextureUploads;
    public int UnityTexturedDrawCount { get; private set; }
    public int UnityTerrainDrawCount { get; private set; }
    public int UnityNormalMappedDrawCount { get; private set; }

    public int UnityWorldDrawCount { get; private set; }
    public int UnityTreeLodDrawCount { get; private set; }
#if UNITY_EDITOR
    private readonly Dictionary<uint, int> capturedUnitySurfaces = new();
#endif

    private void DrawUnityWorld()
    {
        if (unityWorldCommands == null)
        {
            unityCamera = GetComponent<UnityEngine.Camera>();
            var shader = Resources.Load<UnityEngine.Shader>("CodeWalkerUnityWorld");
            if (shader == null) throw new InvalidOperationException("Missing Unity world prototype shader.");
            unityWorldMaterial = new Material(shader) { enableInstancing = SystemInfo.supportsInstancing };
            unitySurfaceProperties = new MaterialPropertyBlock();
            unitySkyProperties = new MaterialPropertyBlock();
            unityWaterProperties = new MaterialPropertyBlock();
            unityWorldCommands = new CommandBuffer { name = "CodeWalker Unity world meshes" };
            unityShadowCommands = new CommandBuffer { name = "CodeWalker Unity directional shadows" };
            unityCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, unityShadowCommands);
            unityFarShadowCommands = new CommandBuffer { name = "CodeWalker Unity distant shadows" };
            unityCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, unityFarShadowCommands);
            unityCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, unityWorldCommands);
        }

        var camera = rendererWorld.camera;
        visibleMaps.Clear();
        unityWorldCommands.Clear();
        UnityWorldDrawCount = UnityTexturedDrawCount = UnityTerrainDrawCount = UnityWaterDrawCount = 0;
        UnityGrassInstanceCount = 0;
        UnityTreeLodDrawCount = 0;
#if UNITY_EDITOR
        if (captureRenderedEntities) capturedUnitySurfaces.Clear();
#endif
        UnityOverlayDrawCount = 0;
        UnityTransparentDrawCount = 0;
        UnityCloudDrawCount = 0;
        UnityNormalMappedDrawCount = 0;
        UnityFragmentPartCount = 0;
        UnitySkinnedSurfaceDrawCount = 0;
        deferredUnitySurfaces.Clear();
        // Match the CodeWalker view without moving the Unity transform that drives controls.
        var pose = Matrix4x4.TRS(ToUnity(camera.Position),
            Quaternion.LookRotation(ToUnity(camera.ViewDirection), ToUnity(camera.UpDirection)), Vector3.one);
        var projection = camera.IsOrthographic || camera.IsMapView
            ? Matrix4x4.Ortho(-unityCamera.aspect * camera.OrthographicSize / 2,
                unityCamera.aspect * camera.OrthographicSize / 2, -camera.OrthographicSize / 2,
                camera.OrthographicSize / 2, camera.ZNear, camera.ZFar)
            : Matrix4x4.Perspective(camera.FieldOfView * Mathf.Rad2Deg, unityCamera.aspect, camera.ZNear, camera.ZFar);
        var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * pose.inverse;
        unityWorldCommands.SetViewProjectionMatrices(view, projection);
        unityWorldCommands.SetGlobalVector("_CodeWalkerWorldEye", ToUnity(camera.Position));
        unityWorldCommands.SetGlobalInt("_CodeWalkerLocalLightCount", 0);
        unityWorldCommands.SetGlobalFloat("_CodeWalkerNativeHdr", rendererWorld.NativeHdr ? 1f : 0f);
        unityWorldCommands.SetGlobalVector("_CodeWalkerWind", ToShaderVector(rendererWorld.CurrentWindVector));
        remainingMeshUploads = 12;
        remainingTextureUploads = 24;
        uploadTicksThisFrame = 0;
        if (rendererWorld.renderskydome && !camera.IsMapView)
        {
            var atmosphere = rendererWorld.weather.CurrentValues;
            unitySkyProperties.SetVector("_SkyEast", ToShaderVector(atmosphere.skyAzimuthEastCol));
            unitySkyProperties.SetVector("_SkyWest", ToShaderVector(atmosphere.skyAzimuthWestCol));
            unitySkyProperties.SetVector("_SkyHorizon", ToShaderVector(atmosphere.skyAzimuthTransitionCol));
            unitySkyProperties.SetVector("_SkyZenith", ToShaderVector(atmosphere.skyZenithCol));
            unitySkyProperties.SetVector("_SkyTransition", ToShaderVector(atmosphere.skyZenithTransitionCol));
            unitySkyProperties.SetVector("_SkyZenithBlend", ToShaderVector(atmosphere.skyZenithTransition));
            unitySkyProperties.SetFloat("_SkyAzimuthBlend", atmosphere.skyAzimuthTransition);
            unitySkyProperties.SetFloat("_SkyIntensity", rendererWorld.NativeHdr ? atmosphere.skyHdr : Mathf.Min(atmosphere.skyHdr, 1.8f));
            unitySkyProperties.SetVector("_SkySunDirection", ToUnity(rendererWorld.WorldLights.CurrentSunDir));
            float sunHdr = rendererWorld.NativeHdr ? atmosphere.skySunHdr : Mathf.Min(atmosphere.skySunHdr, 4.8f);
            var skySunColour = atmosphere.skySunCol * sunHdr;
            unitySkyProperties.SetVector("_SkySunColour", new Vector3(skySunColour.X, skySunColour.Y, skySunColour.Z));
            unitySkyProperties.SetVector("_SkySunMie", new Vector4(atmosphere.skySunMie.X * atmosphere.skySunMie.Y,
                atmosphere.skySunMie.Y, 0.00003f * atmosphere.skySunInfluenceRadius, atmosphere.skySunMie.Z));
            DrawUnitySkydome(camera);
            if (rendererWorld.timecycle.IsNightTime) DrawUnityMoon(camera);
        }
        var lights = rendererWorld.WorldLights.Params;
        var sun = ToUnity(lights.LightDir);
        unityWorldCommands.SetGlobalVector("_SunDirection", sun);
        unityWorldCommands.SetGlobalVector("_SunColour", UnityLightColour(lights.LightDirColour));
        unityWorldCommands.SetGlobalVector("_AmbientLight", UnityLightColour(lights.LightDirAmbColour));
        unityWorldCommands.SetGlobalVector("_AmbientNaturalUp", UnityLightColour(lights.LightNaturalAmbUp));
        unityWorldCommands.SetGlobalVector("_AmbientNaturalDown", UnityLightColour(lights.LightNaturalAmbDown));
        unityWorldCommands.SetGlobalVector("_AmbientArtificialUp", UnityLightColour(lights.LightArtificialAmbUp));
        unityWorldCommands.SetGlobalVector("_AmbientArtificialDown", UnityLightColour(lights.LightArtificialAmbDown));
        PrepareUnityShadows(camera, sun);
        DrawUnityClouds(camera);
        var pickables = rendererWorld.RenderedDrawables;
        pickables.Clear();
        if (viewMode == ViewMode.World)
        {
            var weather = rendererWorld.weather.CurrentWeatherType;
            source.Space.GetVisibleYmaps(camera, timeFilter ? (int)rendererWorld.timeofday : -1,
                !weatherFilter || weather == null ? new MetaHash(0) : weather.NameHash, visibleMaps);
            var entities = rendererWorld.UpdateWorldLod(visibleMaps);
            BindUnityLocalLights(camera, entities);
            DrawUnityWorldEntities(entities);
            if (rendererWorld.rendergrass &&
                rendererWorld.renderworldMaxLOD == rage__eLodType.LODTYPES_DEPTH_ORPHANHD) DrawUnityGrass();
            if (rendererWorld.rendercars) DrawUnityCarGenerators();
            DrawUnityWater(camera, sun);
        }
        else if (viewMode == ViewMode.Ymaps)
        {
            LoadNamedYmaps();
            foreach (var map in visibleMaps.Values) DrawUnityYmap(map);
            if (rendererWorld.rendergrass) DrawUnityGrass();
            if (rendererWorld.rendercars) DrawUnityCarGenerators();
        }
        else DrawUnityModel();
        DrawDeferredUnitySurfaces();
        if (selectRequested && viewMode != ViewMode.Model) SelectEntityAtPointer();
        DrawUnityWorldOverlays();
        DrawUnitySelection();
        DrawUnityNightLights(pose);
        FinishUnityShadows();
        unityWorldCommands.SetViewProjectionMatrices(unityCamera.worldToCameraMatrix, unityCamera.projectionMatrix);
        selectRequested = false;
        if (UnityWorldDrawCount > 0) FramesPresented++;
        if (Time.frameCount % 120 == 0) EvictUnityMeshes(Time.frameCount);
    }

    private int remainingMeshUploads;
    private long uploadTicksThisFrame;
    private static readonly long UploadBudgetTicks = System.Diagnostics.Stopwatch.Frequency * 3 / 1000;
    private string framedModel;

    private void DrawUnityMoon(CodeWalker.World.Camera camera)
    {
        if (!rendererWorld.rendermoon) return;
        var sky = rendererWorld.weather.CurrentValues;
        if (sky.skyMoonDiscSize <= 0 || sky.skyMoonIten <= 0) return;
        var texture = AcquireUnityTexture(LookupUnityTextureDictionary(2640562617, 234339206), Time.frameCount, false);
        if (texture == null) return;
        var lights = rendererWorld.WorldLights;
        var direction = ToUnity(lights.CurrentMoonDir);
        var orientation = Quaternion.LookRotation(direction, ToUnity(lights.MoonAxis));
        float distance = Mathf.Min(100, camera.ZFar * 0.5f);
        float radius = distance * sky.skyMoonDiscSize * 0.008f;
        var colour = sky.skyMoonCol * sky.skyMoonIten;
        unitySkyProperties.SetTexture("_MoonTex", texture);
        unitySkyProperties.SetVector("_MoonColour", new Vector4(colour.X, colour.Y, colour.Z, 1));
        var matrix = Matrix4x4.TRS(ToUnity(camera.Position) + direction * distance, orientation, Vector3.one * radius);
        unityWorldCommands.DrawProcedural(matrix, unityWorldMaterial, 16, MeshTopology.Triangles, 6, 1, unitySkyProperties);
    }

    private void DrawUnitySkydome(CodeWalker.World.Camera camera)
    {
        const uint skyDictionary = 2640562617;
        const uint starField = 1064311147;
        var dictionary = source.Cache.GetYdd(skyDictionary);
        if (dictionary?.Loaded != true || dictionary.Dict == null) return;
        foreach (var drawable in dictionary.Dict.Values)
        {
            var mesh = GetUnityMeshEntry(drawable)?.Mesh;
            if (mesh == null) return;
            var matrix = Matrix4x4.TRS(ToUnity(camera.Position), Quaternion.identity, Vector3.one * 10);
            unityWorldCommands.DrawMesh(mesh, matrix, unityWorldMaterial, 0, 1, unitySkyProperties);
            var texture = AcquireUnityTexture(LookupUnityTextureDictionary(skyDictionary, starField), Time.frameCount, false);
            if (texture != null)
            {
                var atmosphere = rendererWorld.weather.CurrentValues;
                float intensity = atmosphere.skyStarsIten * 5;
                if (!rendererWorld.NativeHdr) intensity = Mathf.Max(intensity, 1.25f);
                if (!rendererWorld.NativeHdr && atmosphere.skyHdr != 0)
                    intensity *= Mathf.Clamp01(1 / (Mathf.Min(atmosphere.skyHdr, 1.8f) * 25));
                unitySkyProperties.SetTexture("_SkyStarField", texture);
                unitySkyProperties.SetFloat("_SkyStarIntensity", intensity);
                unityWorldCommands.DrawMesh(mesh, matrix, unityWorldMaterial, 0, 11, unitySkyProperties);
            }
            return;
        }
    }

    private readonly HashSet<YmapEntityDef> unityStreamingParents = new();
    private bool UnityWorldMeshesReady { get; set; }

    private void DrawUnityWorldEntities(IReadOnlyList<YmapEntityDef> entities)
    {
        unityStreamingParents.Clear();
        foreach (var entity in entities)
        {
            uint clip = entity.Archetype?.ClipDict.Hash ?? 0;
            if (clip != 0) source.Cache.GetYcd(clip);
        }
        if (rendererWorld.waitforchildrentoload)
        {
            foreach (var entity in entities)
            {
                var parent = entity.Parent;
                if (parent?.Archetype == null || entity.Archetype == null || entity.IsMlo ||
                    unityStreamingParents.Contains(parent) || !rendererWorld.RenderIsEntityFinalRender(entity) ||
                    !rendererWorld.RenderIsEntityFinalRender(parent)) continue;
                var childDrawable = source.Cache.TryGetDrawable(entity.Archetype);
                if (GetUnityMeshEntry(childDrawable)?.Mesh != null) continue;
                var fallback = source.Cache.TryGetDrawable(parent.Archetype);
                if (GetUnityMeshEntry(fallback)?.Mesh != null) unityStreamingParents.Add(parent);
            }
        }
        int requested = 0, submitted = 0;
        foreach (var entity in entities)
        {
            if (entity.Archetype == null || !rendererWorld.RenderIsEntityFinalRender(entity)) continue;
            if (!entity.IsMlo) requested++;
            if (DrawUnityEntity(entity) && !entity.IsMlo) submitted++;
        }
        foreach (var parent in unityStreamingParents) DrawUnityEntity(parent);
        UnityWorldMeshesReady = requested > 0 && submitted * 100 >= requested * 95;
    }

    private bool DrawUnityEntity(YmapEntityDef entity)
    {
        var archetype = entity?.Archetype;
        if (!rendererWorld.renderentities || archetype == null ||
            !rendererWorld.RenderIsEntityFinalRender(entity)) return false;
        if (entity.IsMlo && rendererWorld.renderinteriors)
        {
            var interior = entity.MloInstance;
            bool submitted = false;
            if (interior?.Entities != null)
                foreach (var child in interior.Entities) submitted |= DrawUnityEntity(child);
            if (interior?.EntitySets != null)
                foreach (var set in interior.EntitySets)
                    if (set?.VisibleOrForced == true && set.Entities != null)
                        foreach (var child in set.Entities) submitted |= DrawUnityEntity(child);
            if (submitted) return true;
        }
        var drawable = source.Cache.TryGetDrawable(archetype);
        var q = entity.Orientation;
        var matrix = Matrix4x4.TRS(ToUnity(entity.Position), new Quaternion(-q.X, -q.Z, -q.Y, q.W), ToUnity(entity.Scale));
        uint tintIndex = entity._CEntityDef.tintValue;
        bool castShadow = CanCastUnityWorldShadow(entity);
        bool submittedDrawable = SubmitUnityDrawable(drawable, archetype, matrix, tintIndex: tintIndex, castShadow: castShadow);
        var cloth = (drawable as FragDrawable)?.OwnerFragment?.DrawableCloth;
        if (cloth != null && cloth != drawable)
            submittedDrawable |= SubmitUnityDrawable(cloth, archetype, matrix, tintIndex: tintIndex, castShadow: castShadow);
        if (!submittedDrawable) return false;
        if (TrackRenderedEntities)
            rendererWorld.RenderedDrawables.Add(new CodeWalker.Rendering.RenderedDrawable
                { Drawable = drawable, Archetype = archetype, Entity = entity });
        return true;
    }

    private bool SubmitUnityDrawable(DrawableBase drawable, Archetype archetype, Matrix4x4 matrix,
        int instanceCount = 0, uint tintIndex = 0, bool castShadow = true, bool fragmentPartPositioned = false)
    {
        var entry = GetUnityMeshEntry(drawable);
        if (entry?.Mesh == null) return false;
        var animatedSurfaces = instanceCount == 0 ? EvaluateUnityAnimation(drawable, archetype, entry) : null;
        int frame = Time.frameCount;
        bool submitted = false;
        for (int surface = 0; surface < entry.Diffuse.Length; surface++)
        {
            if (entry.Proxies[surface] && !rendererWorld.renderproxies) continue;
            var texture = GetUnityDiffuse(drawable, archetype, entry.Diffuse[surface], frame);
            bool treeBillboard = entry.TreeNormals[surface].w > 0;
            if ((entry.DistanceMaps[surface] || treeBillboard) && texture == null) continue;
            var kind = entry.SurfaceKinds[surface];
            if (kind == UnitySurfaceKind.NightOnly && !rendererWorld.timecycle.IsNightTime) continue;
            submitted = true;
#if UNITY_EDITOR
            if (captureRenderedEntities && instanceCount == 0)
            {
                uint shader = entry.Geometries[surface].Shader?.FileName.Hash ?? 0;
                capturedUnitySurfaces.TryGetValue(shader, out int count);
                capturedUnitySurfaces[shader] = count + 1;
            }
#endif
            bool waterSurface = kind is UnitySurfaceKind.Water or UnitySurfaceKind.WaterFoam;
            bool transparent = instanceCount == 0 && kind is UnitySurfaceKind.Glass or UnitySurfaceKind.Decal or UnitySurfaceKind.Alpha;
            bool deferSurface = transparent || waterSurface;
            var properties = deferSurface ? GetDeferredProperties() : unitySurfaceProperties;
            properties.Clear();
            bool cable = entry.Lines[surface];
            if (cable) properties.SetFloat("_WorldCable", texture != null ? 2 : 1);
            if (entry.DistanceMaps[surface]) properties.SetFloat("_WorldDistanceMap", 1);
            if (treeBillboard)
            {
                properties.SetVector("_WorldTreeNormal", entry.TreeNormals[surface]);
                properties.SetVector("_WorldTreeParams", entry.TreeParameters[surface]);
            }
            var surfaceMatrix = matrix;
            var animated = animatedSurfaces?[surface];
            var posed = animated ?? entry.RestSurfaces?[surface];
            if (!fragmentPartPositioned && posed?.Owner is { IsSkinMesh: false } model)
            {
                var pose = model.Owner;
                var bones = pose.Skeleton?.Bones?.Items;
                if (drawable is not FragDrawable && pose.ClipMapEntry != null && bones != null &&
                    model.BoneIndex >= 0 && model.BoneIndex < bones.Length)
                    surfaceMatrix *= ToUnityModelMatrix(bones[model.BoneIndex].AnimTransform);
                else if (model.UseTransform)
                    surfaceMatrix *= ToUnityModelMatrix(model.Transform);
            }
            if (entry.SkinSurfaces[surface] && posed != null)
                SetUnitySkinPose(properties, posed);
            if (animated?.globalAnimUVEnable == true)
            {
                properties.SetFloat("_WorldAnimUvEnabled", 1);
                properties.SetVector("_WorldAnimUv0", ToShaderVector(animated.globalAnimUV0));
                properties.SetVector("_WorldAnimUv1", ToShaderVector(animated.globalAnimUV1));
            }
            if (transparent) properties.SetFloat("_WorldAlphaMode", 1);
            if (waterSurface)
            {
                properties.SetFloat("_WorldWaterTexture", texture != null ? 1 : 0);
                properties.SetFloat("_WorldWaterShaderMode", entry.WaterShaderModes[surface]);
            }
            if (instanceCount == 0 && entry.WindDeformation[surface])
                properties.SetFloat("_WorldWindDeformation", 1);
            bool baseAlpha = entry.Terrain[surface] == null && !transparent &&
                entry.TintMode[surface] != 3;
            if ((baseAlpha || entry.Cutout[surface] || instanceCount > 0) && texture != null)
                properties.SetFloat("_Cutout", 1);
            if (entry.Emissive[surface]) properties.SetFloat("_WorldEmission", 1);
            if (texture != null)
            {
                properties.SetTexture("_MainTex", texture);
                UnityTexturedDrawCount++;
            }
            if (instanceCount == 0)
            {
                var overlay = GetUnityDiffuse(drawable, archetype, entry.DiffuseOverlay[surface], frame);
                if (overlay != null)
                {
                    properties.SetTexture("_DiffuseOverlay", overlay);
                    properties.SetFloat("_DiffuseOverlayEnabled", 1);
                }
                var palette = GetUnityDiffuse(drawable, archetype, entry.TintPalette[surface], frame);
                if (palette != null)
                {
                    properties.SetTexture("_WorldTintPalette", palette);
                    properties.SetFloat("_WorldTintMode", entry.TintMode[surface]);
                    properties.SetFloat("_WorldTintRow", (Mathf.Min(tintIndex, palette.height - 1) + 0.5f) / palette.height);
                }
            }
            if (instanceCount == 0)
            {
                var normalMap = GetUnityDiffuse(drawable, archetype, entry.NormalMaps[surface], frame, true);
                if (normalMap != null)
                {
                    properties.SetTexture("_WorldNormalMap", normalMap);
                    properties.SetFloat("_WorldNormalEncoding", 1);
                    UnityNormalMappedDrawCount++;
                }
                var specular = GetUnityDiffuse(drawable, archetype, entry.SpecularMaps[surface], frame, true);
                if (specular != null)
                {
                    properties.SetTexture("_WorldSpecularMap", specular);
                    properties.SetFloat("_WorldSpecularEnabled", 1);
                }
                properties.SetVector("_WorldMaterialResponse", entry.MaterialResponse[surface]);
                properties.SetVector("_WorldSpecularMask", entry.SpecularMasks[surface]);
            }
            BindUnityTerrain(drawable, archetype, entry.Terrain[surface], frame, texture, entry.NormalMaps[surface], properties);
            if (deferSurface)
            {
                var position = ToUnity(rendererWorld.camera.Position);
                var center = surfaceMatrix.MultiplyPoint3x4(entry.Mesh.bounds.center);
                deferredUnitySurfaces.Add(new DeferredUnitySurface(entry.Mesh, surfaceMatrix, surface, properties, kind,
                    (center - position).sqrMagnitude));
                continue;
            }
            if (instanceCount > 0)
            {
                properties.SetFloat("_GrassTintEnabled", 1);
                properties.SetVectorArray("_GrassTint", grassColors);
                unityWorldCommands.DrawMeshInstanced(entry.Mesh, surface, unityWorldMaterial, 12,
                    grassMatrices, instanceCount, properties);
            }
            else
            {
                unityWorldCommands.DrawMesh(entry.Mesh, surfaceMatrix, unityWorldMaterial, surface,
                    entry.Cutout[surface] ? 15 : 0, properties);
                bool submitShadow = castShadow && !treeBillboard;
#if UNITY_EDITOR
                submitShadow &= !cable || !unitySkipCableShadows;
#endif
                if (submitShadow) SubmitUnityShadow(entry.Mesh, surfaceMatrix, surface);
            }
            UnityWorldDrawCount++;
            if (treeBillboard) UnityTreeLodDrawCount++;
        }
        return submitted;
    }

    private CodeWalker.Rendering.RenderableGeometry[] EvaluateUnityAnimation(DrawableBase drawable, Archetype archetype, UnityMeshEntry entry)
    {
        if (archetype == null || archetype.ClipDict.Hash == 0) return null;
        uint hash = archetype.Hash;
        if (!entry.Animations.TryGetValue(hash, out var animation))
        {
            var clips = source.Cache.GetYcd(archetype.ClipDict.Hash);
            if (clips?.Loaded != true || clips.ClipMap == null) return null;
            var pose = new CodeWalker.Rendering.Renderable();
            pose.Init(drawable);
            pose.Skeleton = pose.Skeleton?.Clone();
            clips.ClipMap.TryGetValue(hash, out pose.ClipMapEntry);
            var surfaces = MatchUnityPoseSurfaces(pose, entry.Geometries);
            foreach (var geometry in surfaces)
                if (geometry?.globalAnimUVEnable == true)
                    clips.ClipMap.TryGetValue(hash + geometry.DrawableGeom.ShaderID + 1u, out geometry.ClipMapEntryUV);
            animation = (pose, surfaces);
            entry.Animations.Add(hash, animation);
        }
        animation.Pose.UpdateAnims(rendererWorld.CurrentAnimationTime);
        return animation.Surfaces;
    }

    private static CodeWalker.Rendering.RenderableGeometry[] MatchUnityPoseSurfaces(
        CodeWalker.Rendering.Renderable pose, DrawableGeometry[] surfaces)
    {
        var byGeometry = new Dictionary<DrawableGeometry, CodeWalker.Rendering.RenderableGeometry>();
        foreach (var model in pose.AllModels)
        foreach (var geometry in model.Geometries)
            byGeometry[geometry.DrawableGeom] = geometry;
        return Array.ConvertAll(surfaces, geometry => byGeometry.GetValueOrDefault(geometry));
    }

    private static Matrix4x4 ToUnityModelMatrix(SharpDX.Matrix m) => new Matrix4x4(
        new Vector4(m.M11, m.M13, m.M12, m.M14),
        new Vector4(m.M31, m.M33, m.M32, m.M34),
        new Vector4(m.M21, m.M23, m.M22, m.M24),
        new Vector4(m.M41, m.M43, m.M42, m.M44));

    private readonly Matrix4x4[] unitySkinMatrices = new Matrix4x4[256];
    public int UnitySkinnedSurfaceDrawCount { get; private set; }

    private void SetUnitySkinPose(MaterialPropertyBlock properties, CodeWalker.Rendering.RenderableGeometry geometry)
    {
        var bones = geometry.BoneTransforms ?? geometry.Owner.Owner.Skeleton?.BoneTransforms;
        if (bones == null || bones.Length == 0 || bones.Length > unitySkinMatrices.Length) return;
        for (int i = 0; i < bones.Length; i++)
        {
            var b = bones[i];
            unitySkinMatrices[i] = new Matrix4x4(
                new Vector4(b.Row1.X, b.Row3.X, b.Row2.X, 0),
                new Vector4(b.Row1.Z, b.Row3.Z, b.Row2.Z, 0),
                new Vector4(b.Row1.Y, b.Row3.Y, b.Row2.Y, 0),
                new Vector4(b.Row1.W, b.Row3.W, b.Row2.W, 1));
        }
        properties.SetFloat("_WorldSkinBoneCount", bones.Length);
        properties.SetMatrixArray("_WorldSkinBones", unitySkinMatrices);
        UnitySkinnedSurfaceDrawCount++;
    }

    private UnityMeshEntry GetUnityMeshEntry(DrawableBase drawable)
    {
        if (drawable == null) return null;
        if (!unityMeshes.TryGetValue(drawable, out var entry))
        {
            if (remainingMeshUploads == 0 || (remainingMeshUploads < 12 && uploadTicksThisFrame >= UploadBudgetTicks)) return null;
            remainingMeshUploads--;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            entry = CreateUnityMesh(drawable);
            uploadTicksThisFrame += System.Diagnostics.Stopwatch.GetTimestamp() - started;
            unityMeshes.Add(drawable, entry);
        }
        entry.LastFrame = Time.frameCount;
        return entry;
    }

    private void DrawUnityClouds(CodeWalker.World.Camera camera)
    {
        if (!rendererWorld.renderskydome || !rendererWorld.renderclouds || camera.IsMapView) return;
        DrawUnityCloudFragment(camera, rendererWorld.individualcloudfrag);
    }

    private void DrawUnityCloudFragment(CodeWalker.World.Camera camera, string name)
    {
        var fragment = rendererWorld.clouds.HatManager?.FindFrag(name);
        if (fragment?.Layers == null) return;
        var matrix = Matrix4x4.TRS(ToUnity(camera.Position), Quaternion.identity,
            ToUnity(fragment.Scale));
        var cloudColor = UnityLightColour(rendererWorld.WorldLights.Params.LightDirColour);
        foreach (var layer in fragment.Layers)
        {
            if (string.IsNullOrEmpty(layer.Filename) || Mathf.Max(camera.Position.Z, 0) < layer.HeightTigger) continue;
            var fileName = System.IO.Path.GetFileNameWithoutExtension(layer.Filename).ToLowerInvariant();
            uint hash = JenkHash.GenHash(fileName);
            var archetype = source.Cache.GetArchetype(hash);
            DrawableBase drawable = archetype != null ? source.Cache.TryGetDrawable(archetype) : null;
            if (archetype == null)
            {
                var ydr = source.Cache.GetYdr(hash);
                if (ydr?.Loaded == true) drawable = ydr.Drawable;
                else if (ydr == null && source.Cache.GetYdd(hash) is YddFile ydd && ydd.Loaded && ydd.Dict != null)
                    foreach (var cloudDrawable in ydd.Dict.Values) { drawable = cloudDrawable; break; }
            }
            var entry = GetUnityMeshEntry(drawable);
            if (entry?.Mesh == null) continue;
            for (int i = 0; i < entry.Diffuse.Length; i++)
            {
                var reference = FindMaterialTexture(entry.Geometries[i], ShaderParamNames.DensitySampler) ?? entry.Diffuse[i];
                var density = GetUnityDiffuse(drawable, archetype, reference, Time.frameCount, true);
                if (density == null) continue;
                unitySurfaceProperties.Clear();
                unitySurfaceProperties.SetTexture("_CloudDensity", density);
                unitySurfaceProperties.SetVector("_CloudColour", cloudColor);
                unityWorldCommands.DrawMesh(entry.Mesh, matrix, unityWorldMaterial, i, 10, unitySurfaceProperties);
                UnityCloudDrawCount++;
            }
        }
    }
    public int UnityCloudDrawCount { get; private set; }

    private readonly Matrix4x4[] grassMatrices = new Matrix4x4[1023];
    private readonly Vector4[] grassColors = new Vector4[1023];
    private readonly List<(YmapGrassInstanceBatch Batch, float Distance)> visibleGrass = new();
    public int UnityGrassInstanceCount { get; private set; }
    private Mesh unitySelectionBounds;

    private void DrawUnitySelection()
    {
        var entity = selectedEntity;
        var archetype = entity?.Archetype;
        if (!showSelectionBounds || archetype == null || viewMode == ViewMode.Model) return;
        if (unitySelectionBounds == null)
        {
            unitySelectionBounds = new Mesh { name = "CodeWalker selection bounds" };
            var corners = new Vector3[8];
            for (int i = 0; i < 8; i++)
                corners[i] = new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f);
            unitySelectionBounds.vertices = corners;
            unitySelectionBounds.SetIndices(new[] { 0, 1, 0, 2, 0, 4, 1, 3, 1, 5, 2, 3,
                2, 6, 3, 7, 4, 5, 4, 6, 5, 7, 6, 7 }, MeshTopology.Lines, 0);
        }
        var q = entity.Orientation;
        var transform = Matrix4x4.TRS(ToUnity(entity.Position), new Quaternion(-q.X, -q.Z, -q.Y, q.W), ToUnity(entity.Scale));
        var bounds = Matrix4x4.TRS(ToUnity((archetype.BBMin + archetype.BBMax) * 0.5f), Quaternion.identity,
            ToUnity(archetype.BBMax - archetype.BBMin));
        unityWorldCommands.DrawMesh(unitySelectionBounds, transform * bounds, unityWorldMaterial, 0, 3);
    }

    private void DrawUnityGrass()
    {
        if (!SystemInfo.supportsInstancing) return;
        var camera = rendererWorld.camera;
        visibleGrass.Clear();
        foreach (var map in visibleMaps.Values)
        {
            if (map.GrassInstanceBatches == null ||
                (viewMode == ViewMode.World && !rendererWorld.RenderWorldYmapIsVisible(map))) continue;
            foreach (var batch in map.GrassInstanceBatches)
            {
                if (batch.Archetype == null || batch.Instances == null) continue;
                var offset = batch.Position - camera.Position;
                float distance = batch.Batch.lodDist * rendererWorld.renderworldDetailDistMult * 0.75f;
                var p = camera.Position;
                var min = batch.AABBMin - new DxVector(distance);
                var max = batch.AABBMax + new DxVector(distance);
                if (p.X < min.X || p.X > max.X || p.Y < min.Y || p.Y > max.Y || p.Z < min.Z || p.Z > max.Z ||
                    !camera.ViewFrustum.ContainsSphereNoClipNoOpt(ref offset, batch.Radius)) continue;
                var closest = DxVector.Clamp(p, batch.AABBMin, batch.AABBMax) - p;
                visibleGrass.Add((batch, closest.LengthSquared()));
            }
        }
        visibleGrass.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var wind = rendererWorld.CurrentWindVector;
        foreach (var item in visibleGrass)
        {
            var batch = item.Batch;
            var archetype = batch.Archetype;
            var drawable = source.Cache.TryGetDrawable(archetype);
            if (drawable == null) continue;
            var range = batch.Batch.ScaleRange;
            bool bendsInWind = GetUnityMeshEntry(drawable)?.WindGrass == true;
            int count = 0;
            var boundsSize = batch.AABBMax - batch.AABBMin;
            for (int ordinal = 0; ordinal < batch.Instances.Length; ordinal++)
            {
                var instance = batch.Instances[ordinal];
                var p = instance.Position;
                float scale = Mathf.Max(0, Mathf.Lerp(range.X, range.Y, instance.Scale / 255f) + range.Y * range.Z);
                if (scale <= 0) continue;
                var worldPosition = batch.AABBMin + new DxVector(
                    boundsSize.X * p.u0, boundsSize.Y * p.u1, boundsSize.Z * p.u2) / 65535f;
                var position = ToUnity(worldPosition);
                float normalX = instance.NormalX * (2f / 255) - 1;
                float normalZ = instance.NormalY * (2f / 255) - 1;
                float normalY = Mathf.Sqrt(Mathf.Max(0, 1 - normalX * normalX - normalZ * normalZ));
                var slope = new Vector3(normalX, normalY, normalZ);
                var ground = Matrix4x4.Rotate(Quaternion.FromToRotation(Vector3.up, slope));
                float bending = bendsInWind ? (1 + (Mathf.Cos(position.sqrMagnitude) * 0.5f + 0.5f) * wind.W) * wind.Z : 0;
                ground.m01 = wind.X * bending;
                ground.m21 = wind.Y * bending;
                ground.SetColumn(3, new Vector4(position.x, position.y, position.z, 1));
                grassMatrices[count] = ground * Matrix4x4.TRS(Vector3.zero,
                    Quaternion.Euler(0, -(ordinal & 7) * 45, 0), Vector3.one * scale);
                var tint = instance.Color;
                grassColors[count++] = new Vector4(tint.b0 / 255f, tint.b1 / 255f, tint.b2 / 255f, 1);
                if (count != grassMatrices.Length) continue;
                if (SubmitUnityDrawable(drawable, archetype, Matrix4x4.identity, count))
                    UnityGrassInstanceCount += count;
                count = 0;
            }
            if (count > 0 && SubmitUnityDrawable(drawable, archetype, Matrix4x4.identity, count))
                UnityGrassInstanceCount += count;
        }
    }

    private void DrawUnityYmap(YmapFile map)
    {
        if (!map.Loaded || map.RootEntities == null) return;
        if (rendererWorld.usedynamiclod)
        {
            foreach (var entity in map.RootEntities) DrawUnityYmapLod(entity);
            return;
        }
        var entities = rendererWorld.renderchildents ? map.AllEntities : map.RootEntities;
        if (entities == null) return;
        foreach (var entity in entities)
            if (!rendererWorld.renderchildents || entity.Children == null) DrawUnityEntity(entity);
    }

    private bool DrawUnityYmapLod(YmapEntityDef entity)
    {
        var archetype = entity.Archetype;
        if (archetype == null || entity.Ymap?.Loaded != true) return false;
        entity.Ymap.EnsureChildYmaps(source.Cache);
        float distance = Math.Max((entity.Position + entity.BSCenter - rendererWorld.camera.Position).Length()
            - archetype.BSRadius, 1);
        float lodDistance = entity._CEntityDef.lodDist < 1 ? 200 : entity._CEntityDef.lodDist;
        if (distance * rendererWorld.lodthreshold < lodDistance && entity.ChildrenMerged?.Length > 0)
        {
            bool ready = true;
            foreach (var child in entity.ChildrenMerged) ready &= DrawUnityYmapLod(child);
            if (ready || !rendererWorld.waitforchildrentoload) return true;
        }
        return DrawUnityEntity(entity);
    }

    private void DrawUnityModel()
    {
        string name = modelName.Trim();
        if (!uint.TryParse(name, out uint hash)) hash = JenkHash.GenHash(name);
        var cache = source.Cache;
        FragType fragmentAsset = null;
        modelArchetype = cache.GetArchetype(hash);
        modelDrawable = modelArchetype != null ? cache.TryGetDrawable(modelArchetype) : null;
        if (modelArchetype == null)
        {
            if (cache.GetYmap(hash) is YmapFile map)
            {
                DrawUnityYmap(map);
                return;
            }
            var drawableFile = cache.GetYdr(hash);
            if (drawableFile != null)
                modelDrawable = drawableFile.Loaded ? drawableFile.Drawable : null;
            else if (cache.GetYft(hash) is YftFile fragment && fragment.Loaded)
            {
                fragmentAsset = fragment.Fragment;
                modelDrawable = fragment.Fragment?.Drawable;
            }
        }
        if (!SubmitUnityDrawable(modelDrawable, modelArchetype, Matrix4x4.identity)) return;
        fragmentAsset ??= (modelDrawable as FragDrawable)?.OwnerFragment;
        DrawUnityFragmentParts(fragmentAsset, modelArchetype, Matrix4x4.identity);
        if (framedModel == name) return;
        framedModel = name;
        var bounds = unityMeshes[modelDrawable].Mesh.bounds;
        var direction = new Vector3(0.55f, -0.3f, 1).normalized;
        transform.SetPositionAndRotation(bounds.center - direction * Mathf.Max(2, bounds.extents.magnitude * 2.8f),
            Quaternion.LookRotation(direction));
    }

    private static Color UnitySkyColor(SharpDX.Vector4 value) =>
        new(value.X * value.W, value.Y * value.W, value.Z * value.W, 1);

    private static Vector4 ToShaderVector(SharpDX.Vector4 value) => new(value.X, value.Y, value.Z, value.W);

    private static Vector3 UnityLightColour(SharpDX.Color4 value) => new(value.Red, value.Green, value.Blue);

    private void DrawUnityWater(CodeWalker.World.Camera camera, Vector3 sun)
    {
        UnityWaterDrawCount = 0;
        if (!showWater) return;
        unityWaterProperties.SetVector("_WaterViewer", ToUnity(camera.Position));
        unityWaterProperties.SetFloat("_CodeWalkerWaterTime", (float)(rendererWorld.CurrentAnimationTime % 1000));
        unityWaterProperties.SetVector("_SunDirection", sun);
        unityWaterProperties.SetColor("_WaterSky", UnitySkyColor(rendererWorld.weather.CurrentValues.skyZenithCol));
        var lights = rendererWorld.WorldLights.Params;
        unityWaterProperties.SetVector("_WaterSunColour", UnityLightColour(lights.LightDirColour));
        unityWaterProperties.SetVector("_WaterAmbientColour", UnityLightColour(lights.LightDirAmbColour));
        unityWaterProperties.SetVector("_WaterNaturalUp", UnityLightColour(lights.LightNaturalAmbUp));
        unityWaterProperties.SetVector("_WaterNaturalDown", UnityLightColour(lights.LightNaturalAmbDown));
        const uint graphicsDictionary = 3154743001;
        int frame = Time.frameCount;
        var bump = AcquireUnityTexture(LookupUnityTextureDictionary(graphicsDictionary, 2826194296), frame, true);
        var secondBump = AcquireUnityTexture(LookupUnityTextureDictionary(graphicsDictionary, 209023451), frame, true);
        var waterFog = AcquireUnityTexture(LookupUnityTextureDictionary(graphicsDictionary, 4047019542), frame, false);
        unityWaterProperties.SetFloat("_WaterBumpsReady", bump != null && secondBump != null ? 1 : 0);
        unityWaterProperties.SetFloat("_WaterFogReady", waterFog != null ? 1 : 0);
        if (bump != null) unityWaterProperties.SetTexture("_WaterBump", bump);
        if (secondBump != null) unityWaterProperties.SetTexture("_WaterBumpSecond", secondBump);
        if (waterFog != null) unityWaterProperties.SetTexture("_WaterFog", waterFog);
        foreach (var quad in water.GetVisibleQuads(camera, water.WaterQuads))
        {
            if (!quad.z.HasValue || quad.Type < 0 || quad.Type > 4) continue;
            if (!unityWaterMeshes.TryGetValue(quad, out var mesh))
            {
                var shape = new CodeWalker.Rendering.RenderableWaterQuad();
                shape.Init(quad);
                var positions = Array.ConvertAll(shape.Vertices, vertex => ToUnity(vertex.Position));
                var colors = Array.ConvertAll(shape.Vertices, vertex =>
                    new Color32(255, 255, 255, (byte)(vertex.Colour >> 24)));
                var indices = Array.ConvertAll(shape.Indices, index => (int)index);
                mesh = new Mesh { name = "CodeWalker water quad", vertices = positions, colors32 = colors, triangles = indices };
                mesh.UploadMeshData(true);
                unityWaterMeshes.Add(quad, mesh);
            }
            unityWorldCommands.DrawMesh(mesh, Matrix4x4.identity, unityWorldMaterial, 0, 2, unityWaterProperties);
            UnityWaterDrawCount++;
        }
    }

    private void ClearUnityWaterMeshes()
    {
        foreach (var mesh in unityWaterMeshes.Values) Destroy(mesh);
        unityWaterMeshes.Clear();
        UnityWaterDrawCount = 0;
    }

    private static UnityMeshEntry CreateUnityMesh(DrawableBase drawable)
    {
        var models = drawable.DrawableModels;
        var lod = models?.High ?? models?.Med ?? models?.Low ?? models?.VLow;
        if (lod == null) return new UnityMeshEntry();
        bool windGrass = false;
        var positions = new List<Vector3>();
        var coordinates = new List<Vector2>();
        var normals = new List<Vector3>();
        var tangents = new List<Vector4>();
        var layerCoordinates = new List<Vector2>();
        var terrainWeights = new List<Vector4>();
        var vertexLighting = new List<Vector4>();
        List<Vector4> skinWeights = null;
        List<Vector4> skinIndices = null;
        var surfaces = new List<List<int>>();
        var lines = new List<bool>();
        var skinSurfaces = new List<bool>();
        var diffuse = new List<TextureBase>();
        var distanceMaps = new List<bool>();
        var treeNormals = new List<Vector4>();
        var treeParameters = new List<Vector4>();
        var geometries = new List<DrawableGeometry>();
        var diffuseOverlays = new List<TextureBase>();
        var tintPalettes = new List<TextureBase>();
        var tintModes = new List<byte>();
        var emissive = new List<bool>();
        var proxies = new List<bool>();
        var normalMaps = new List<TextureBase>();
        var specularMaps = new List<TextureBase>();
        var materialResponse = new List<Vector4>();
        var specularMasks = new List<Vector3>();
        var cutout = new List<bool>();
        var windDeformation = new List<bool>();
        var waterShaderModes = new List<byte>();
        var surfaceKinds = new List<UnitySurfaceKind>();
        var terrain = new List<UnityTerrainSurface>();
        foreach (var model in lod)
        {
            if (model?.Geometries == null) continue;
            foreach (var geometry in model.Geometries)
            {
                var data = geometry?.VertexData;
                var geometryIndices = geometry?.IndexBuffer?.Indices;
                if (data?.Info == null || data.VertexBytes == null || geometryIndices == null ||
                    (data.Info.Flags & 1) == 0 || data.Info.GetComponentType((int)VertexSemantics.Position) != VertexComponentType.Float3 ||
                    data.VertexStride <= 0 || data.VertexCount > data.VertexBytes.Length / data.VertexStride) continue;
                var terrainSurface = FindTerrain(geometry);
                uint shaderFile = geometry.Shader?.FileName.Hash ?? 0;
                bool treeBillboard = shaderFile == 4113118754; // trees_lod2.sps
                int weightsChannel = (int)VertexSemantics.BlendWeights;
                int indicesChannel = (int)VertexSemantics.BlendIndices;
                bool hasSkin = (data.Info.Flags & (1u << weightsChannel)) != 0 &&
                    (data.Info.Flags & (1u << indicesChannel)) != 0;
                if (hasSkin && skinWeights == null)
                {
                    skinWeights = new List<Vector4>(positions.Count + data.VertexCount);
                    skinIndices = new List<Vector4>(positions.Count + data.VertexCount);
                    for (int i = 0; i < positions.Count; i++)
                    {
                        skinWeights.Add(Vector4.zero);
                        skinIndices.Add(Vector4.zero);
                    }
                }
                int offset = positions.Count;
                const int uvChannel = (int)VertexSemantics.TexCoord0;
                const int normalChannel = (int)VertexSemantics.Normal;
                const int tangentChannel = (int)VertexSemantics.Tangent;
                var uvType = (data.Info.Flags & (1u << uvChannel)) != 0
                    ? data.Info.GetComponentType(uvChannel) : default;
                var normalType = (data.Info.Flags & (1u << normalChannel)) != 0
                    ? data.Info.GetComponentType(normalChannel) : default;
                var tangentType = (data.Info.Flags & (1u << tangentChannel)) != 0
                    ? data.Info.GetComponentType(tangentChannel) : default;
                for (int vertex = 0; vertex < data.VertexCount; vertex++)
                {
                    positions.Add(ToUnity(data.GetVector3(vertex, (int)VertexSemantics.Position)));
                    if (skinWeights != null)
                    {
                        var weights = hasSkin ? data.GetUByte4(vertex, weightsChannel) : default;
                        var bones = hasSkin ? data.GetUByte4(vertex, indicesChannel) : default;
                        skinWeights.Add(new Vector4(weights.R, weights.G, weights.B, weights.A) / 255);
                        skinIndices.Add(new Vector4(bones.R, bones.G, bones.B, bones.A));
                    }
                    var uv = ReadUnityUv(data, vertex, uvChannel, uvType);
                    coordinates.Add(uv);
                    int lightChannel = (int)VertexSemantics.Colour0;
                    var light = (data.Info.Flags & (1u << lightChannel)) == 0
                        ? new SharpDX.Color(255, 0, 0, 255) : data.GetColour(vertex, lightChannel);
                    int secondColor = (int)VertexSemantics.Colour1;
                    var blend = (data.Info.Flags & (1u << secondColor)) == 0
                        ? new SharpDX.Color(128, 128, 128, 255) : data.GetColour(vertex, secondColor);
                    vertexLighting.Add(new Vector4(light.R / 255f, light.G / 255f, light.B / 255f, blend.B / 255f));
                    int maskChannel = (int)VertexSemantics.TexCoord1;
                    var maskType = (data.Info.Flags & (1u << maskChannel)) != 0
                        ? data.Info.GetComponentType(maskChannel) : default;
                    layerCoordinates.Add(maskType == VertexComponentType.Nothing
                        ? (terrainSurface == null ? uv : new Vector2(0.5f, 0.5f))
                        : ReadUnityUv(data, vertex, maskChannel, maskType));
                    if (treeBillboard)
                    {
                        int sizeChannel = (int)VertexSemantics.TexCoord2;
                        var size = (data.Info.Flags & (1u << sizeChannel)) == 0 ? Vector2.zero :
                            ReadUnityUv(data, vertex, sizeChannel, data.Info.GetComponentType(sizeChannel));
                        terrainWeights.Add(new Vector4(size.x, size.y, 0, 0));
                    }
                    else if (terrainSurface == null)
                    {
                        terrainWeights.Add(new Vector4(0, 0, 0, light.A / 255f));
                    }
                    else
                    {
                        terrainWeights.Add(new Vector4(blend.B / 255f, blend.G / 255f, light.A / 255f, 0));
                    }
                    Vector3 normal = Vector3.zero;
                    if (normalType == VertexComponentType.Float3)
                        normal = ToUnity(data.GetVector3(vertex, normalChannel));
                    else if (normalType == VertexComponentType.RGBA8SNorm)
                    {
                        var value = data.GetRGBA8SNorm(vertex, normalChannel);
                        normal = new Vector3(value.X, value.Z, value.Y);
                    }
                    normals.Add(normal);
                    var tangent = tangentType switch
                    {
                        VertexComponentType.Float4 => data.GetVector4(vertex, tangentChannel),
                        VertexComponentType.Half4 => ReadUnityHalf4(data, vertex, tangentChannel),
                        VertexComponentType.RGBA8SNorm => data.GetRGBA8SNorm(vertex, tangentChannel),
                        _ => SharpDX.Vector4.Zero
                    };
                    // The Y/Z axis exchange reverses the cross product used by the source shader.
                    tangents.Add(new Vector4(tangent.X, tangent.Z, tangent.Y, tangent.W));
                }
                var indices = new List<int>();
                int count = (int)Math.Min((uint)geometryIndices.Length, geometry.IndicesCount);
                bool lineList = shaderFile == 3854885487; // cable.sps
                int primitiveSize = lineList ? 2 : 3;
                for (int index = 0; index + primitiveSize <= count; index += primitiveSize)
                {
                    int a = geometryIndices[index], b = geometryIndices[index + 1];
                    if (a >= data.VertexCount || b >= data.VertexCount) continue;
                    if (!lineList)
                    {
                        int c = geometryIndices[index + 2];
                        if (c >= data.VertexCount) continue;
                        indices.Add(offset + a);
                        indices.Add(offset + c);
                    }
                    else indices.Add(offset + a);
                    indices.Add(offset + b);
                }
                if (indices.Count == 0) continue;
                surfaces.Add(indices);
                lines.Add(lineList);
                skinSurfaces.Add(hasSkin);
                geometries.Add(geometry);
                proxies.Add((model.RenderMaskFlags & 1) == 0);
                var distanceMap = lineList ? null : FindMaterialTexture(geometry, ShaderParamNames.distanceMapSampler);
                var materialColour = lineList ? FindMaterialTexture(geometry, ShaderParamNames.DiffuseSampler)
                    : distanceMap ?? FindDiffuse(geometry);
                if (materialColour == null && shaderFile is 1077877097 or 1471966282 or 3053856997 or 3066724854)
                    materialColour = FindMaterialTexture(geometry, ShaderParamNames.FoamSampler);
                diffuse.Add(materialColour);
                distanceMaps.Add(distanceMap != null);
                var treeNormal = treeBillboard ? FindMaterialVector(geometry, ShaderParamNames.treeLod2Normal) : default;
                treeNormals.Add(new Vector4(treeNormal.X, treeNormal.Z, treeNormal.Y, treeBillboard ? 1 : 0));
                treeParameters.Add(treeBillboard ? ToShaderVector(FindMaterialVector(geometry, ShaderParamNames.treeLod2Params)) : default);
                diffuseOverlays.Add(FindMaterialTexture(geometry, ShaderParamNames.DiffuseSampler2));
                tintPalettes.Add(FindMaterialTexture(geometry, ShaderParamNames.TintPaletteSampler));
                tintModes.Add(geometry.Shader?.FileName.Hash switch
                {
                    2245870123 or 3334613197 or 1229591973 => 2,
                    231364109 or 3294641629 or 731050667 => 3,
                    _ => 1
                });
                normalMaps.Add(FindMaterialTexture(geometry, ShaderParamNames.BumpSampler));
                specularMaps.Add(FindMaterialTexture(geometry, ShaderParamNames.SpecSampler));
                ReadMaterialResponse(geometry, out var response, out var specMask);
                materialResponse.Add(response);
                specularMasks.Add(specMask);
                terrain.Add(terrainSurface);
                var shader = geometry.Shader;
                windGrass |= shader?.FileName.Hash == 916743331;
                emissive.Add(shader != null && UnityEmissiveShaders.Contains(shader.FileName.Hash));
                string shaderName = shader?.Name.ToCleanString() ?? "";
                surfaceKinds.Add(ClassifyUnitySurface(shaderName, shader?.FileName.Hash ?? 0));
                waterShaderModes.Add(shaderFile switch { 1471966282 or 3053856997 => 1, 3066724854 => 2, _ => 0 });
                windDeformation.Add(shader?.FileName.Hash is 2245870123 or 3334613197 or 1229591973 or
                    2322653400 or 3192134330 or 1224713457 or 4265705004 or 1581835696 or
                    3326705511 or 3085209681 or 3190732435 or 748520668);
                cutout.Add(shader != null && (CutoutShaders.Contains(shader.Name.Hash) ||
                    shaderName.StartsWith("trees", StringComparison.OrdinalIgnoreCase) ||
                    shaderName.StartsWith("cutout", StringComparison.OrdinalIgnoreCase)));
            }
        }
        if (surfaces.Count == 0) return new UnityMeshEntry();
        var mesh = new Mesh { name = "CodeWalker drawable",
            indexFormat = positions.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(positions);
        mesh.SetUVs(0, coordinates);
        mesh.SetUVs(1, layerCoordinates);
        mesh.SetUVs(2, terrainWeights);
        mesh.SetUVs(3, vertexLighting);
        if (skinWeights != null)
        {
            mesh.SetUVs(4, skinWeights);
            mesh.SetUVs(5, skinIndices);
        }
        mesh.subMeshCount = surfaces.Count;
        for (int i = 0; i < surfaces.Count; i++)
            mesh.SetIndices(surfaces[i], lines[i] ? MeshTopology.Lines : MeshTopology.Triangles, i, false);
        mesh.RecalculateBounds();
        if (normals.Exists(normal => normal.sqrMagnitude < 0.001f))
        {
            mesh.RecalculateNormals();
            var calculated = mesh.normals;
            for (int i = 0; i < normals.Count; i++)
                if (normals[i].sqrMagnitude < 0.001f) normals[i] = calculated[i];
        }
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.UploadMeshData(true);
        var sourceSurfaces = geometries.ToArray();
        CodeWalker.Rendering.RenderableGeometry[] restSurfaces = null;
        if (drawable.Skeleton != null)
        {
            // Rigid submodels can be attached to bones even if the archetype has no animation clip.
            var restPose = new CodeWalker.Rendering.Renderable();
            restPose.Init(drawable);
            restSurfaces = MatchUnityPoseSurfaces(restPose, sourceSurfaces);
        }
        return new UnityMeshEntry { Mesh = mesh, Geometries = sourceSurfaces, RestSurfaces = restSurfaces, Lines = lines.ToArray(), SkinSurfaces = skinSurfaces.ToArray(),
            Diffuse = diffuse.ToArray(), DistanceMaps = distanceMaps.ToArray(), Cutout = cutout.ToArray(), WindGrass = windGrass,
            TreeNormals = treeNormals.ToArray(), TreeParameters = treeParameters.ToArray(),
            WindDeformation = windDeformation.ToArray(),
            WaterShaderModes = waterShaderModes.ToArray(),
            Terrain = terrain.ToArray(), SurfaceKinds = surfaceKinds.ToArray(), NormalMaps = normalMaps.ToArray(),
            DiffuseOverlay = diffuseOverlays.ToArray(), TintPalette = tintPalettes.ToArray(), TintMode = tintModes.ToArray(),
            SpecularMaps = specularMaps.ToArray(), MaterialResponse = materialResponse.ToArray(),
            SpecularMasks = specularMasks.ToArray(), Emissive = emissive.ToArray(), Proxies = proxies.ToArray() };
    }

    private void EvictUnityMeshes(int frame)
    {
        foreach (var pair in unityMeshes)
            if (frame - pair.Value.LastFrame > 240) expiredUnityMeshes.Add(pair.Key);
        foreach (var drawable in expiredUnityMeshes)
        {
            Destroy(unityMeshes[drawable].Mesh);
            unityMeshes.Remove(drawable);
        }
        expiredUnityMeshes.Clear();
        EvictUnityTextures(frame);
        EvictUnityOverlays(frame);
    }

    private void StopUnityWorld()
    {
        unityWorldCommands?.Clear();
        unityShadowCommands?.Clear();
        unityFarShadowCommands?.Clear();
        UnityWaterDrawCount = 0;
        UnityGrassInstanceCount = 0;
        UnityWorldDrawCount = UnityTexturedDrawCount = UnityTerrainDrawCount = UnityWaterDrawCount = 0;
    }

    private void DisposeUnityWorld()
    {
        if (unityWorldCommands == null) return;
        unityCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, unityWorldCommands);
        DisposeUnityShadows();
        unityWorldCommands.Release();
        unityWorldCommands = null;
        ClearUnityWaterMeshes();
        ClearUnityOverlays();
        ClearUnityNightLights();
        deferredUnitySurfaces.Clear();
        deferredUnityProperties.Clear();
        Destroy(unityWorldMaterial);
        Destroy(unitySelectionBounds);
        foreach (var entry in unityMeshes.Values) Destroy(entry.Mesh);
        unityMeshes.Clear();
        DisposeUnityTextures();
        UnityWorldDrawCount = UnityTexturedDrawCount = UnityTerrainDrawCount = UnityWaterDrawCount = 0;
    }

    private sealed class UnityTerrainSurface
    {
        public readonly TextureBase[] Layers = new TextureBase[4];
        public readonly TextureBase[] NormalLayers = new TextureBase[4];
        public TextureBase Mask;
        public int BlendMode;
    }

    private static readonly HashSet<uint> CutoutShaders = new()
    {
        JenkHash.GenHash("trees"), JenkHash.GenHash("trees_lod"), JenkHash.GenHash("trees_lod_tnt"),
        JenkHash.GenHash("trees_lod2"), JenkHash.GenHash("trees_normal"),
        JenkHash.GenHash("trees_normal_diffspec"), JenkHash.GenHash("trees_normal_diffspec_tnt"),
        JenkHash.GenHash("trees_normal_spec"), JenkHash.GenHash("cutout_fence"),
        JenkHash.GenHash("cutout_fence_normal"), JenkHash.GenHash("cutout_hard")
    };

    private static readonly int[] TerrainTextureIds =
    {
        Shader.PropertyToID("_Terrain0"), Shader.PropertyToID("_Terrain1"),
        Shader.PropertyToID("_Terrain2"), Shader.PropertyToID("_Terrain3")
    };
    private static readonly int[] TerrainNormalIds =
    {
        Shader.PropertyToID("_TerrainNormal0"), Shader.PropertyToID("_TerrainNormal1"),
        Shader.PropertyToID("_TerrainNormal2"), Shader.PropertyToID("_TerrainNormal3")
    };

    private static UnityTerrainSurface FindTerrain(DrawableGeometry geometry)
    {
        var parameters = geometry.Shader?.ParametersList;
        if (parameters?.Hashes == null || parameters.Parameters == null) return null;
        UnityTerrainSurface terrain = null;
        TextureBase mask = null;
        for (int i = 0; i < Math.Min(parameters.Hashes.Length, parameters.Parameters.Length); i++)
        {
            if (parameters.Parameters[i]?.Data is not TextureBase texture) continue;
            var hash = (ShaderParamNames)parameters.Hashes[i];
            if (hash == ShaderParamNames.lookupSampler) mask = texture;
            int layer = hash switch
            {
                ShaderParamNames.TextureSampler_layer0 => 0,
                ShaderParamNames.TextureSampler_layer1 => 1,
                ShaderParamNames.TextureSampler_layer2 => 2,
                ShaderParamNames.TextureSampler_layer3 => 3,
                _ => -1
            };
            int normalLayer = hash switch
            {
                ShaderParamNames.BumpSampler_layer0 => 0,
                ShaderParamNames.BumpSampler_layer1 => 1,
                ShaderParamNames.BumpSampler_layer2 => 2,
                ShaderParamNames.BumpSampler_layer3 => 3,
                _ => -1
            };
            if (layer < 0 && normalLayer < 0) continue;
            terrain ??= new UnityTerrainSurface();
            if (layer >= 0) terrain.Layers[layer] = texture;
            if (normalLayer >= 0) terrain.NormalLayers[normalLayer] = texture;
        }
        if (terrain == null) return null;
        terrain.Mask = mask;
        terrain.BlendMode = geometry.Shader.Name.Hash switch
        {
            137526804 => 1,
            295525123 or 417637541 or 3965214311 or 4186046662 => 2,
            _ => 0
        };
        return terrain;
    }

    private void BindUnityTerrain(DrawableBase drawable, Archetype archetype, UnityTerrainSurface terrain,
        int frame, Texture2D diffuse, TextureBase normal, MaterialPropertyBlock properties)
    {
        if (terrain == null) return;
        int loaded = 0;
        var fallback = diffuse ?? Texture2D.grayTexture;
        for (int i = 0; i < terrain.Layers.Length; i++)
        {
            var layer = GetUnityDiffuse(drawable, archetype, terrain.Layers[i], frame);
            if (layer != null) loaded++;
            properties.SetTexture(TerrainTextureIds[i], layer ?? fallback);
        }
        if (loaded == 0) return;
        var diffuseNormal = GetUnityDiffuse(drawable, archetype, normal, frame, true);
        bool hasNormals = diffuseNormal != null;
        for (int i = 0; i < terrain.NormalLayers.Length; i++)
        {
            var layer = GetUnityDiffuse(drawable, archetype, terrain.NormalLayers[i], frame, true);
            hasNormals |= layer != null;
            properties.SetTexture(TerrainNormalIds[i], layer ?? diffuseNormal ?? Texture2D.grayTexture);
        }
        properties.SetFloat("_TerrainNormalEnabled", hasNormals ? 1 : 0);
        var mask = GetUnityDiffuse(drawable, archetype, terrain.Mask, frame, true);
        if (mask != null) properties.SetTexture("_TerrainMask", mask);
        properties.SetFloat("_TerrainMaskEnabled", mask != null ? 1 : 0);
        properties.SetFloat("_TerrainBlend", terrain.BlendMode + 1);
        UnityTerrainDrawCount++;
    }

    private static Vector2 ReadUnityUv(VertexData data, int vertex, int channel, VertexComponentType type)
    {
        if (type == VertexComponentType.Float2)
        {
            var value = data.GetVector2(vertex, channel);
            return new Vector2(value.X, value.Y);
        }
        if (type == VertexComponentType.Half2)
        {
            var value = data.GetHalf2(vertex, channel);
            return new Vector2((float)value.X, (float)value.Y);
        }
        return Vector2.zero;
    }

    private static SharpDX.Vector4 ReadUnityHalf4(VertexData data, int vertex, int channel)
    {
        var half = data.GetHalf4(vertex, channel);
        return new SharpDX.Vector4((float)half.X, (float)half.Y, (float)half.Z, (float)half.W);
    }

    private sealed class UnityTextureEntry
    {
        public Texture2D Texture;
        public int LastFrame;
    }

    private readonly Dictionary<(CodeWalker.GameFiles.Texture, bool), UnityTextureEntry> unityTextures = new();
    private readonly List<(CodeWalker.GameFiles.Texture, bool)> expiredUnityTextures = new();
    private readonly Dictionary<(Archetype, uint, bool), (CodeWalker.GameFiles.Texture Texture, int RefreshFrame)> externalUnityTextures = new();
    private readonly List<(Archetype, uint, bool)> expiredExternalTextures = new();

    private static TextureBase FindDiffuse(DrawableGeometry geometry)
    {
        var parameters = geometry.Shader?.ParametersList;
        if (parameters?.Hashes == null || parameters.Parameters == null) return null;
        TextureBase fallback = null;
        for (int i = 0; i < Math.Min(parameters.Hashes.Length, parameters.Parameters.Length); i++)
        {
            if (parameters.Parameters[i]?.Data is not TextureBase texture) continue;
            switch ((ShaderParamNames)parameters.Hashes[i])
            {
                case ShaderParamNames.DiffuseSampler: return texture;
                case ShaderParamNames.TextureSampler_layer0:
                case ShaderParamNames.TextureSampler:
                case ShaderParamNames.TextureGrassSampler:
                case ShaderParamNames.DensitySampler:
                    fallback ??= texture;
                    break;
            }
        }
        return fallback;
    }

    private static SharpDX.Vector4 FindMaterialVector(DrawableGeometry geometry, ShaderParamNames parameter)
    {
        var list = geometry.Shader?.ParametersList;
        if (list?.Hashes == null || list.Parameters == null) return default;
        int index = Array.IndexOf(list.Hashes, (MetaName)parameter);
        return index >= 0 && index < list.Parameters.Length && list.Parameters[index]?.Data is SharpDX.Vector4 vector
            ? vector : default;
    }

    private static TextureBase FindMaterialTexture(DrawableGeometry geometry, ShaderParamNames sampler)
    {
        var parameters = geometry.Shader?.ParametersList;
        if (parameters?.Hashes == null || parameters.Parameters == null) return null;
        for (int i = 0; i < Math.Min(parameters.Hashes.Length, parameters.Parameters.Length); i++)
            if ((ShaderParamNames)parameters.Hashes[i] == sampler &&
                parameters.Parameters[i]?.Data is TextureBase normal) return normal;
        return null;
    }

    private static void ReadMaterialResponse(DrawableGeometry geometry, out Vector4 response, out Vector3 mask)
    {
        response = new Vector4(1, 0, 0, 0);
        mask = Vector3.zero;
        var parameters = geometry.Shader?.ParametersList;
        if (parameters?.Hashes == null || parameters.Parameters == null) return;
        for (int i = 0; i < Math.Min(parameters.Hashes.Length, parameters.Parameters.Length); i++)
        {
            if (parameters.Parameters[i]?.Data is not SharpDX.Vector4 value) continue;
            switch ((ShaderParamNames)parameters.Hashes[i])
            {
                case ShaderParamNames.bumpiness: response.x = value.X; break;
                case ShaderParamNames.specularIntensityMult: response.y = value.X; break;
                case ShaderParamNames.specularFalloffMult: response.z = value.X; break;
                case ShaderParamNames.specMapIntMask: mask = new Vector3(value.X, value.Y, value.Z); break;
            }
        }
    }

    private Texture2D GetUnityDiffuse(DrawableBase drawable, Archetype archetype, TextureBase reference, int frame, bool linear = false)
    {
        if (reference == null) return null;
        var texture = reference as CodeWalker.GameFiles.Texture
            ?? drawable.ShaderGroup?.TextureDictionary?.Lookup(reference.NameHash);
        if (texture == null)
        {
            var key = (archetype, (uint)reference.NameHash, rendererWorld.renderhdtextures);
            if (externalUnityTextures.TryGetValue(key, out var resolved) && frame < resolved.RefreshFrame)
                return AcquireUnityTexture(resolved.Texture, frame, linear);
            var cache = source.Cache;
            uint dictionary = archetype?.TextureDict.Hash ?? 0;
            if (rendererWorld.renderhdtextures && archetype != null)
            {
                uint asset = archetype._BaseArchetypeDef.assetName;
                uint high = cache.TryGetHDTextureHash(asset);
                if (high != asset) texture = LookupUnityTextureDictionary(high, reference.NameHash);
            }
            for (int depth = 0; dictionary != 0 && depth < 16 && texture == null; depth++)
            {
                uint high = rendererWorld.renderhdtextures ? cache.TryGetHDTextureHash(dictionary) : dictionary;
                if (high != dictionary) texture = LookupUnityTextureDictionary(high, reference.NameHash);
                texture ??= LookupUnityTextureDictionary(dictionary, reference.NameHash);
                dictionary = cache.TryGetParentYtdHash(dictionary);
            }
            if (texture == null)
            {
                var resident = cache.TryGetTextureDictForTexture(reference.NameHash);
                if (resident?.Loaded == true) texture = resident.TextureDict?.Lookup(reference.NameHash);
            }
            if (texture != null)
                externalUnityTextures[key] = (texture, frame + 120 + (int)((uint)reference.NameHash & 63));
        }

        return AcquireUnityTexture(texture, frame, linear);
    }

    private Texture2D AcquireUnityTexture(CodeWalker.GameFiles.Texture texture, int frame, bool linear)
    {
        if (texture == null) return null;
        var key = (texture, linear);
        if (!unityTextures.TryGetValue(key, out var entry))
        {
            if (remainingTextureUploads == 0 || (remainingTextureUploads < 24 && uploadTicksThisFrame >= UploadBudgetTicks)) return null;
            remainingTextureUploads--;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            entry = new UnityTextureEntry { Texture = UploadUnityTexture(texture, linear) };
            uploadTicksThisFrame += System.Diagnostics.Stopwatch.GetTimestamp() - started;
            unityTextures.Add(key, entry);
        }
        entry.LastFrame = frame;
        return entry.Texture;
    }

    private CodeWalker.GameFiles.Texture LookupUnityTextureDictionary(uint dictionary, uint texture)
    {
        if (dictionary == 0) return null;
        var ytd = source.Cache.GetYtd(dictionary);
        return ytd?.Loaded == true ? ytd.TextureDict?.Lookup(texture) : null;
    }

    private static Texture2D UploadUnityTexture(CodeWalker.GameFiles.Texture texture, bool linear)
    {
        var data = texture.Data?.FullData;
        if (data == null || texture.Width == 0 || texture.Height == 0) return null;
        var format = texture.Format switch
        {
            CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT1 => UnityEngine.TextureFormat.DXT1,
            CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT5 => UnityEngine.TextureFormat.DXT5,
            CodeWalker.GameFiles.TextureFormat.D3DFMT_BC7 => UnityEngine.TextureFormat.BC7,
            CodeWalker.GameFiles.TextureFormat.D3DFMT_ATI2 => UnityEngine.TextureFormat.BC5,
            _ => UnityEngine.TextureFormat.BGRA32
        };
        int width = texture.Width;
        int height = texture.Height;
        int levels = Mathf.Clamp(texture.Levels, 1, 1 + Mathf.FloorToInt(Mathf.Log(Mathf.Max(width, height), 2)));
        Texture2D result;
        if (format != UnityEngine.TextureFormat.BGRA32)
        {
            if (!SystemInfo.SupportsTextureFormat(format)) return null;
            int blockSize = format == UnityEngine.TextureFormat.DXT1 ? 8 : 16;
            int firstMip = 0, offset = 0, length = 0, retainedLevels = 0;
            for (int mip = 0; mip < levels; mip++)
            {
                int w = Mathf.Max(1, width >> mip), h = Mathf.Max(1, height >> mip);
                int size = ((w + 3) / 4) * ((h + 3) / 4) * blockSize;
                if (offset + length + size > data.Length) break;
                if (Mathf.Max(w, h) > 1024 && mip + 1 < levels)
                {
                    firstMip++;
                    offset += size;
                    continue;
                }
                length += size;
                retainedLevels++;
            }
            if (retainedLevels == 0) return null;
            width = Mathf.Max(1, width >> firstMip);
            height = Mathf.Max(1, height >> firstMip);
            if ((width > 4 && width % 4 != 0) || (height > 4 && height % 4 != 0)) return null;
            var compressed = new byte[length];
            Buffer.BlockCopy(data, offset, compressed, 0, length);
            result = new Texture2D(width, height, format, retainedLevels, linear);
            if (result.GetRawTextureData<byte>().Length != compressed.Length)
            {
                Destroy(result);
                return null;
            }
            result.LoadRawTextureData(compressed);
            result.Apply(false, true);
        }
        else
        {
            int mip = 0;
            while (mip + 1 < levels && Mathf.Max(width >> mip, height >> mip) > 1024) mip++;
            byte[] pixels;
            try { pixels = CodeWalker.Utils.DDSIO.GetPixels(texture, mip); }
            catch (Exception) { return null; }
            width = Mathf.Max(1, width >> mip);
            height = Mathf.Max(1, height >> mip);
            if (pixels == null || pixels.Length != width * height * 4) return null;
            result = new Texture2D(width, height, format, true, linear);
            result.SetPixelData(pixels, 0);
            result.Apply(true, true);
        }
        result.name = texture.Name;
        result.anisoLevel = 8;
        result.filterMode = FilterMode.Trilinear;
        return result;
    }

    private void EvictUnityTextures(int frame)
    {
        foreach (var pair in externalUnityTextures)
            if (frame - pair.Value.RefreshFrame > 240) expiredExternalTextures.Add(pair.Key);
        foreach (var key in expiredExternalTextures) externalUnityTextures.Remove(key);
        expiredExternalTextures.Clear();
        foreach (var pair in unityTextures)
            if (frame - pair.Value.LastFrame > 240) expiredUnityTextures.Add(pair.Key);
        foreach (var texture in expiredUnityTextures)
        {
            Destroy(unityTextures[texture].Texture);
            unityTextures.Remove(texture);
        }
        expiredUnityTextures.Clear();
    }

    private void DisposeUnityTextures()
    {
        foreach (var entry in unityTextures.Values) Destroy(entry.Texture);
        unityTextures.Clear();
        externalUnityTextures.Clear();
    }

    private static Vector3 ToUnity(DxVector value) => new(value.X, value.Z, value.Y);
}
