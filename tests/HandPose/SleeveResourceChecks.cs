using NOVR.MotionControls;
using UnityEngine;
using U = UnityEngine.Object;

internal static class SleeveResourceChecks
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var side in new[] { 1, 2 })
            foreach (var operation in new[] { "vertices", "tangents", "renderer", "sleeve material", "sleeve fade" })
            {
                var source = CreateSource();
                var before = U.Created.Count;
                ResourceFault.Operation = operation;
                ResourceFault.Occurrence = side;
                var failed = false;
                try
                {
                    using var unexpected = source.Create();
                }
                catch (InvalidOperationException error) when (error.Message == "Injected " + operation + " failure")
                {
                    failed = true;
                }
                finally
                {
                    ResourceFault.Operation = null;
                }
                check(failed, $"Sleeve {side} did not exercise failure at {operation}");
                var allocated = U.Created.Skip(before).ToArray();
                check(allocated.OfType<Mesh>().Count() == side, "Failure did not reach the expected first/second sleeve mesh");
                check(allocated.Where(o => o is Mesh or GameObject or SkinnedMeshRenderer).All(o => o.DestroyCount == 1),
                    "Sleeve construction rollback leaked or double-destroyed an owned resource");
                check(source.Root.Children.Count == 0, "Failed sleeves left copied bones or renderers under the borrowed root");
                source.CheckBorrowed(check);

                // Retry on the same native pilot, tracking root and material owner.
                before = U.Created.Count;
                var recovered = source.Create();
                check(recovered.Count == 2 && recovered.Renderer(0) != null && recovered.Renderer(1) != null,
                    "Rollback prevented a complete two-sleeve retry");
                check(recovered.Renderer(0)!.bones.All(bone => !source.Source.bones.Contains(bone)),
                    "Sleeves must pose copied bones rather than the native pilot");
                check(recovered.Renderer(0)!.sharedMaterials.Single() == source.Materials.Copy,
                    "Sleeve renderer lost the borrowed material owner's returned material");
                recovered.Dispose();
                recovered.Dispose();
                check(recovered.Count == 0 && source.Root.Children.Count == 0,
                    "Disposal did not remove both renderers and every copied bone");
                check(U.Created.Skip(before).Where(o => o is Mesh or GameObject or SkinnedMeshRenderer).All(o => o.DestroyCount == 1),
                    "Successful sleeve disposal must be complete and idempotent");
                source.CheckBorrowed(check);
            }

        var baseline = CreateSource();
        using var sleeves = baseline.Create();
        var shift = new Vector3(.12f, -.08f, .04f);
        sleeves.UpdateBaseline(shift);
        var renderer = sleeves.Renderer(0)!;
        check(renderer.quality == SkinQuality.Bone4 && sleeves.Renderer(1)!.quality == SkinQuality.Bone4,
            "Private sleeves must retain all influences even under low global skinning quality");
        for (var i = 0; i < baseline.Source.bones.Length; i++)
        {
            check(Vector3.Distance(renderer.bones[i].position, baseline.Source.bones[i].position + shift) < .00001f,
                "Copied bone baseline did not preserve the native pose plus seat shift");
            check(Quaternion.Angle(renderer.bones[i].rotation, baseline.Source.bones[i].rotation) < .08f,
                "Copied bone baseline changed native orientation");
            check(renderer.bones[i].localScale.Equals(baseline.Source.bones[i].lossyScale),
                "Copied bone baseline lost native scale");
        }
        check(Vector3.Distance(renderer.transform.position, baseline.Source.transform.position + shift) < .00001f,
            "Sleeve renderer baseline lost the native renderer offset");
        var restMesh = renderer.sharedMesh;
        var restWeights = restMesh.boneWeights;
        for (var i = 0; i < restMesh.vertices.Length; i++)
        {
            var w = restWeights[i];
            check(w.weight0 >= w.weight1 && w.weight1 >= w.weight2 && w.weight2 >= w.weight3,
                "Unity sleeve mesh must receive descending bone weights");
            Vector3 Skin(int bone) => (renderer.bones[bone].localToWorldMatrix * restMesh.bindposes[bone]).MultiplyPoint3x4(restMesh.vertices[i]);
            var skinned = Skin(w.boneIndex0) * w.weight0 + Skin(w.boneIndex1) * w.weight1 +
                Skin(w.boneIndex2) * w.weight2 + Skin(w.boneIndex3) * w.weight3;
            check(Vector3.Distance(skinned, baseline.Source.transform.TransformPoint(restMesh.vertices[i]) + shift) < .00001f,
                "Adding elbow support must preserve the fitted sleeve's rest surface exactly");
        }
        var copiedPositions = renderer.bones.Select(b => b.position).ToArray();
        var copiedRotations = renderer.bones.Select(b => b.rotation).ToArray();
        var nativeRotations = baseline.Source.bones.Select(b => b.rotation).ToArray();
        foreach (var index in new[] { 1, 2, 4, 5 })
        {
            baseline.Source.bones[index].rotation = Quaternion.Euler(160, -120, 85);
            baseline.Source.bones[index].position += new Vector3(.12f, -.07f, .19f);
        }
        sleeves.UpdateBaseline(shift);
        for (var i = 0; i < baseline.Source.bones.Length; i++)
        {
            check(Vector3.Distance(renderer.bones[i].position, copiedPositions[i]) < .00001f,
                "Native head-turn/arm animation changed the visual IK reference lengths");
            check(Quaternion.Angle(renderer.bones[i].rotation, copiedRotations[i]) < .08f,
                "Native animation changed the sleeve's wrist-roll reference");
            baseline.Source.bones[i].position = baseline.BonePositions[i];
            baseline.Source.bones[i].rotation = nativeRotations[i];
        }
        sleeves.Resize(.73f);
        var vertices = renderer.sharedMesh.vertices;
        sleeves.Resize(.73f);
        check(ReferenceEquals(vertices, renderer.sharedMesh.vertices), "Unchanged thickness should not rebuild the sleeve mesh");
        baseline.CheckBorrowed(check);

        var glove = new GameObject("borrowed glove").transform;
        glove.position = baseline.Source.bones[2].position + shift;
        sleeves.Update(0, glove, tracked: false, enabled: true, collective: false, transitionProgress: 1);
        check(!renderer.enabled, "Tracking loss must hide the sleeve");
        check(renderer.localBounds.size.x > 0 && renderer.localBounds.size.y > 0 && renderer.localBounds.size.z > 0,
            "Real sleeve bounds must enclose the copied arm even while tracking is absent");
        var supportIndex = baseline.Source.bones.Length;
        check(renderer.bones.Length == baseline.Source.bones.Length + 2 && renderer.sharedMesh.bindposes.Length == renderer.bones.Length,
            "Private elbow supports must have matching owned bones and bind poses");
        foreach (var collective in new[] { false, true })
            foreach (var lift in new[] { -.10f, 0f, .10f })
            {
                glove.position = baseline.Source.bones[0].position + shift + new Vector3(-.12f, -.26f + lift, .24f);
                glove.rotation = collective ? CollectiveHandPoses.Rotation(true) : Quaternion.Euler(0, 0, 90);
                sleeves.UpdateBaseline(shift);
                sleeves.Update(0, glove, tracked: true, enabled: true, collective: collective, transitionProgress: 1);
                var upper = renderer.bones[0];
                var fore = renderer.bones[1];
                var wrist = renderer.bones[2];
                var support = renderer.bones[supportIndex];
                check(Vector3.Distance(support.position, fore.position) < .00001f &&
                    Quaternion.Angle(support.rotation, Quaternion.Slerp(upper.rotation, fore.rotation, .5f)) < .08f,
                    "Elbow support must follow the solved hinge rather than native animation");
                check(Vector3.Dot(upper.up, (fore.position - upper.position).normalized) > .999f &&
                    Vector3.Dot(fore.up, (wrist.position - fore.position).normalized) > .999f,
                    "Both arm frames must follow their solved segment axes through collective travel");
                check(Vector3.Distance(wrist.position, glove.position) < .0001f,
                    "The sleeve correction must preserve a reachable authored glove socket");
                var solved = renderer.bones.Take(3).Select(b => (b.position, b.rotation)).ToArray();
                foreach (var index in new[] { 1, 2 })
                {
                    baseline.Source.bones[index].rotation = Quaternion.Euler(175, 120, -100);
                    baseline.Source.bones[index].position += new Vector3(.08f, .11f, -.07f);
                }
                sleeves.UpdateBaseline(shift);
                sleeves.Update(0, glove, tracked: true, enabled: true, collective: collective, transitionProgress: 1);
                for (var i = 0; i < 3; i++)
                    check(Vector3.Distance(renderer.bones[i].position, solved[i].position) < .00001f &&
                        Quaternion.Angle(renderer.bones[i].rotation, solved[i].rotation) < .08f,
                        "Native head-turn animation cannot leave a stationary tracked arm twisted");
                for (var i = 0; i < baseline.Source.bones.Length; i++)
                {
                    baseline.Source.bones[i].position = baseline.BonePositions[i];
                    baseline.Source.bones[i].rotation = nativeRotations[i];
                }
            }
        var copied = renderer.bones[0].position;
        U.Destroy(baseline.Source);
        sleeves.UpdateBaseline(shift * 2);
        check(renderer.bones[0].position.Equals(copied), "Destroyed native renderer must not supply a new baseline");

        // Issue #5: Early return in PilotSleeves.Create must leave no leaked objects
        // and UpdateBaseline/Update must never throw IndexOutOfRangeException.
        var mismatched = CreateSource();
        var beforeMismatch = U.Created.Count;
        using (var emptySleeves = new PilotSleeves(mismatched.Root, mismatched.Source, mismatched.Materials,
            Array.Empty<BoneWeight>(), mismatched.Source.sharedMesh.uv))
        {
            check(emptySleeves.Count == 0, "Mismatched bone weights abort sleeve creation cleanly");
            check(mismatched.Root.Children.Count == 0, "Aborted sleeve creation must not leak child bones under the borrowed root");
            emptySleeves.UpdateBaseline(shift);
            emptySleeves.Update(0, glove, tracked: true, enabled: true, collective: false, transitionProgress: 1);
            check(U.Created.Skip(beforeMismatch).Where(o => o is Mesh or GameObject or SkinnedMeshRenderer).All(o => o.DestroyCount == 1),
                "Aborted sleeve creation leaves no undisposed resources");
        }

        // Issue #21: Null entries in SkinnedMeshRenderer.bones must not crash sleeve
        // creation or per-frame baseline updates.
        var sparse = CreateSource();
        var paddedBones = new Transform[sparse.Source.bones.Length + 1];
        paddedBones[0] = null!;
        Array.Copy(sparse.Source.bones, 0, paddedBones, 1, sparse.Source.bones.Length);
        sparse.Source.bones = paddedBones;
        var paddedBindposes = new Matrix4x4[sparse.Source.sharedMesh.bindposes.Length + 1];
        paddedBindposes[0] = Matrix4x4.identity;
        Array.Copy(sparse.Source.sharedMesh.bindposes, 0, paddedBindposes, 1, sparse.Source.sharedMesh.bindposes.Length);
        sparse.Source.sharedMesh.bindposes = paddedBindposes;
        sparse.Source.sharedMesh.boneWeights = sparse.Source.sharedMesh.boneWeights
            .Select(w => new BoneWeight { boneIndex0 = w.boneIndex0 + 1, weight0 = w.weight0 })
            .ToArray();
        using (var sparseSleeves = sparse.Create())
        {
            check(sparseSleeves.Count == 2, "Null bone slots in SkinnedMeshRenderer.bones do not prevent sleeve creation");
            sparseSleeves.UpdateBaseline(shift);
            sparseSleeves.Update(0, glove, tracked: true, enabled: true, collective: false, transitionProgress: 1);
        }

        // Issue #46: Shoulder cap triangles must append to the submesh that owns
        // the arm/shoulder vertices rather than hardcoding submesh 0.
        var multiVerts = new List<SleeveVector3>();
        var multiNormals = new List<SleeveVector3>();
        var multiUv = new List<SleeveVector2>();
        var multiSkin = new List<PilotSleeveGeometry.Skin>();
        var submesh1Tris = new List<int>();
        const int capSides = 12;
        var capLevels = new[] { -.43f, -.3f, -.18f, -.10f, -.04f, 0f };
        for (var ring = 0; ring < capLevels.Length; ring++)
            for (var i = 0; i <= capSides; i++)
            {
                var angle = i * MathF.Tau / capSides;
                var n = new SleeveVector3(MathF.Cos(angle), 0, MathF.Sin(angle));
                multiVerts.Add(new SleeveVector3(n.X * .047f, capLevels[ring], n.Z * .036f));
                multiNormals.Add(n);
                multiUv.Add(new SleeveVector2(i / (float)capSides, ring / 5f));
                multiSkin.Add(ring < 2
                    ? new PilotSleeveGeometry.Skin(4, 1, 0, 0, .7f, .3f, 0, 0)
                    : new PilotSleeveGeometry.Skin(5, 6, 1, 0, ring == 5 ? .5f : .7f, ring == 5 ? .3f : 0, ring == 5 ? .2f : .3f, 0));
                if (ring > 0 && i < capSides)
                {
                    var a = (ring - 1) * (capSides + 1) + i;
                    var b = ring * (capSides + 1) + i;
                    submesh1Tris.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            }
        var multiGeometry = new PilotSleeveGeometry(
            multiVerts.ToArray(), multiNormals.ToArray(), multiUv.ToArray(), multiSkin.ToArray(),
            new[] { Array.Empty<int>(), submesh1Tris.ToArray() },
            4, 5, 6, new SleeveVector3(0, -.45f, 0), new SleeveVector3(0, -.22f, 0),
            new PilotSleeveGeometry.Frame(SleeveVector3.Zero, SleeveVector3.UnitX, SleeveVector3.UnitY, SleeveVector3.UnitZ), 1);
        check(multiGeometry.Triangles[0].Length == 0 && multiGeometry.Triangles[1].Length > submesh1Tris.Count,
            "Shoulder cap triangles must be appended to the submesh owning the shoulder rim, not hardcoded to submesh 0");
    }

    private sealed record SleeveSource(Transform Root, SkinnedMeshRenderer SourceRenderer, PilotHandMaterials Materials,
        Vector3[] Vertices, Vector3[] BonePositions)
    {
        internal SkinnedMeshRenderer Source => SourceRenderer;
        internal PilotSleeves Create() => new(Root, Source, Materials, Source.sharedMesh.boneWeights, Source.sharedMesh.uv);
        internal void CheckBorrowed(Action<bool, string> check)
        {
            check(Root.gameObject.DestroyCount == 0 && Source.DestroyCount == 0 && Source.transform.gameObject.DestroyCount == 0,
                "Sleeve owner destroyed a borrowed tracking root or native pilot");
            check(Source.sharedMesh.DestroyCount == 0 && Source.sharedMaterials[0].DestroyCount == 0 && Materials.Copy.DestroyCount == 0,
                "Sleeve owner destroyed a borrowed source mesh or material");
            check(Source.sharedMesh.vertices.SequenceEqual(Vertices) && Source.bones.Select(b => b.position).SequenceEqual(BonePositions),
                "Sleeve construction, resizing, or disposal mutated native mesh/bone data");
            check(Source.quality == SkinQuality.Bone1, "Private sleeves must not change the borrowed renderer's skinning quality");
        }
    }

    private static SleeveSource CreateSource()
    {
        ResourceFault.Operation = null;
        var root = new GameObject("borrowed tracking root").transform;
        var native = new GameObject("borrowed native pilot").AddComponent<SkinnedMeshRenderer>();
        native.quality = SkinQuality.Bone1;
        native.transform.position = new Vector3(2, 3, 4);
        native.sharedMaterials = new[] { new Material() };
        var bones = new List<Transform>();
        var positions = new List<Vector3>();
        var weights = new List<BoneWeight>();
        var uv = new List<Vector2>();
        var indices = new List<int>();
        var bindposes = new List<Matrix4x4>();
        for (var side = 0; side < 2; side++)
        {
            var x = side == 0 ? -.2f : .2f;
            foreach (var (name, y) in new[] { ("upperarm", 0f), ("forearm", .3f), ("hand", .6f) })
            {
                var bone = new GameObject(name + (side == 0 ? "_L" : "_R")).transform;
                bone.SetParent(native.transform, false);
                bone.localPosition = new Vector3(x, y, 0);
                bones.Add(bone);
                bindposes.Add(Matrix4x4.TRS(bone.localPosition, Quaternion.identity, Vector3.one).inverse);
            }
            var start = positions.Count;
            for (var ring = 0; ring < 2; ring++)
                for (var segment = 0; segment < 8; segment++)
                {
                    var angle = segment * MathF.PI / 4;
                    positions.Add(new(x + .05f * MathF.Cos(angle), ring == 0 ? .05f : .58f, .05f * MathF.Sin(angle)));
                    weights.Add(new BoneWeight { boneIndex0 = side * 3 + ring, weight0 = 1 });
                    uv.Add(new(segment / 8f, ring));
                    var next = (segment + 1) % 8;
                    if (ring == 0)
                        indices.AddRange(new[] { start + segment, start + next, start + 8 + next, start + segment, start + 8 + next, start + 8 + segment });
                }
        }
        native.bones = bones.ToArray();
        native.rootBone = native.bones[0];
        native.sharedMesh = new Mesh
        {
            vertices = positions.ToArray(),
            normals = positions.Select(_ => Vector3.forward).ToArray(),
            uv = uv.ToArray(),
            boneWeights = weights.ToArray(),
            bindposes = bindposes.ToArray(),
            triangles = indices.ToArray(),
            subMeshCount = 1
        };
        return new(root, native, new PilotHandMaterials(), positions.ToArray(), bones.Select(b => b.position).ToArray());
    }
}

namespace NOVR.MotionControls
{
    // Native mesh readback, shared material creation and shader alpha evaluation
    // are boundaries. Resource ownership, mesh fitting and bounds are real code.
    internal static class PilotMeshData
    {
        internal static Vector3[]? ReadVectors(Mesh mesh, UnityEngine.Rendering.VertexAttribute attribute) =>
            attribute == UnityEngine.Rendering.VertexAttribute.Position ? mesh.vertices : mesh.normals;
        internal static int[][] Indices(Mesh mesh) => new[] { mesh.triangles };
    }
    internal sealed class PilotHandMaterials
    {
        internal readonly Material Copy = new();
        internal Material Sleeve(Material source)
        {
            ResourceFault.Check("sleeve material");
            return Copy;
        }
    }
    internal sealed class PilotSleeveFade
    {
        internal PilotSleeveFade(Material[] materials) => ResourceFault.Check("sleeve fade");
        internal bool Apply(float opacity) => opacity > 0;
    }
    internal static class TrackedControllers
    {
        internal static bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
