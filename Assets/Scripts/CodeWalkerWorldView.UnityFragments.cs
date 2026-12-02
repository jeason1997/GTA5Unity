using CodeWalker.GameFiles;
using UnityEngine;
using DxVector = SharpDX.Vector3;

public sealed partial class CodeWalkerWorldView
{
    public int UnityFragmentPartCount { get; private set; }

    private void DrawUnityFragmentParts(FragType fragment, Archetype archetype, Matrix4x4 matrix)
    {
        if (fragment == null) return;
        if (SubmitUnityDrawable(fragment.DrawableCloth, archetype, matrix)) UnityFragmentPartCount++;
        var lod = fragment.PhysicsLODGroup?.PhysicsLOD1;
        var children = lod?.Children?.data_items;
        var poses = lod?.FragTransforms?.Matrices;
        if (children == null || poses == null) return;
        FragDrawable frontWheel = null, rearWheel = null;
        foreach (var child in children)
        {
            if (child?.Drawable1?.AllModels?.Length > 0)
            {
                int wheel = UnityWheelAxle(child.BoneTag);
                if (wheel == 1) frontWheel ??= child.Drawable1;
                if (wheel == 2) rearWheel ??= child.Drawable1;
            }
        }

        for (int i = 0; i < children.Length && i < poses.Length; i++)
        {
            var child = children[i];
            if (child == null) continue;
            var part = child.Drawable1;
            int axle = UnityWheelAxle(child.BoneTag);
            if (part?.AllModels?.Length is not > 0)
                part = axle == 1 ? frontWheel ?? rearWheel : axle == 2 ? rearWheel ?? frontWheel : null;
            var pose = poses[i];
            if (child.BoneTag is 26418 or 5857 or 5858 or 5859 or 26398)
            {
                pose.M11 = pose.M33 = -1;
                pose.M22 = 1;
                pose.M12 = pose.M13 = pose.M21 = pose.M23 = pose.M31 = pose.M32 = 0;
            }
            var offset = ToUnity(new DxVector(pose.M41, pose.M42, pose.M43) + lod.PositionOffset);
            var converted = Matrix4x4.identity;
            converted.SetColumn(0, ToUnity(new DxVector(pose.M11, pose.M12, pose.M13)));
            converted.SetColumn(1, ToUnity(new DxVector(pose.M31, pose.M32, pose.M33)));
            converted.SetColumn(2, ToUnity(new DxVector(pose.M21, pose.M22, pose.M23)));
            converted.SetColumn(3, new Vector4(offset.x, offset.y, offset.z, 1));
            if (SubmitUnityDrawable(part, archetype, matrix * converted, fragmentPartPositioned: true)) UnityFragmentPartCount++;
            if (SubmitUnityDrawable(child.Drawable2, archetype, matrix * converted, fragmentPartPositioned: true)) UnityFragmentPartCount++;
        }
    }

    private static int UnityWheelAxle(ushort bone) => bone switch
    {
        27922 or 26418 => 1,
        29921 or 29922 or 29923 or 27902 or 5857 or 5858 or 5859 or 26398 => 2,
        _ => 0
    };

    private void DrawUnityCarGenerators()
    {
        var camera = rendererWorld.camera;
        float distance = 200 * rendererWorld.renderworldDetailDistMult;
        foreach (var map in visibleMaps.Values)
        {
            if (map.CarGenerators == null) continue;
            foreach (var car in map.CarGenerators)
            {
                var offset = car.Position - camera.Position;
                if (offset.LengthSquared() > distance * distance ||
                    !camera.ViewFrustum.ContainsSphereNoClipNoOpt(ref offset, car._CCarGen.perpendicularLength)) continue;
                uint model = car._CCarGen.carModel;
                if (model == 0) model = 418536135;
                var file = source.Cache.GetYft(model);
                if (file?.Loaded != true || file.Fragment == null) continue;
                var q = SharpDX.Quaternion.Multiply(car.Orientation,
                    SharpDX.Quaternion.RotationAxis(DxVector.UnitZ, -Mathf.PI * 0.5f));
                var matrix = Matrix4x4.TRS(ToUnity(car.Position), new Quaternion(-q.X, -q.Z, -q.Y, q.W), Vector3.one);
                if (SubmitUnityDrawable(file.Fragment.Drawable, null, matrix))
                    DrawUnityFragmentParts(file.Fragment, null, matrix);
            }
        }
    }
}
