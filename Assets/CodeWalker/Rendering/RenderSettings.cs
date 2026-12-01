namespace CodeWalker.Rendering
{
    // Defaults from CodeWalker/Properties/Settings.settings used by the world renderer.
    internal static class RenderSettings
    {
        public const bool Wireframe = false;
        public const bool Skydome = true;
        public const bool ShowTimedEntities = true;
        public const bool ShowCollisionMeshes = false;
        public const bool DynamicLOD = true;
        public const int DetailDist = 5;
        public const bool MarkerDepthClip = false;
        public const bool BoundsDepthClip = true;
        public const bool Shadows = true;
        public const int ShadowCascades = 6;
        public const long GPUGeometryCacheSize = 536870912;
        public const long GPUTextureCacheSize = 1073741824;
        public const long GPUBoundCompCacheSize = 134217728;
        public const double GPUCacheTime = 1;
        public const double GPUCacheFlushTime = 0.1;
        public const float CameraSmoothing = 10f;
        public const float CameraSensitivity = 0.005f;
        public const float CameraFieldOfView = 1f;
        public const bool HDR = true;
        public const bool Deferred = true;
    }
}
