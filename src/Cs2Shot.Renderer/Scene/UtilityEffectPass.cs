using System.Numerics;
using Cs2Shot.Core.Models;
using OpenTK.Graphics.OpenGL;
using ValveResourceFormat.Renderer;
using ValveResourceFormat.Utils;

namespace Cs2Shot.Renderer.Scene;

/// <summary>
/// Renders real-time depth-tested volumetric smoke (3D raymarched density grid driven by decoded
/// CS2 <c>m_VoxelFrameData</c>) and procedural soft fire/ember/smoke-wisp effects directly into
/// VRF's HDR scene framebuffer before post-processing (tone mapping + bloom).
/// </summary>
internal sealed class UtilityEffectPass : IDisposable
{
    private const int VolumeSize = 32;
    private const float DefaultVoxelSize = 20f;
    private const float SmokeLifetimeSeconds = 18f;

    private readonly Dictionary<uint, SmokeVolumeEntry> _smokeVolumes = [];
    private readonly List<InfernoPatchGpu> _firePatches = [];

    private int _fullscreenVao;
    private int _quadVao;
    private int _quadVbo;

    private int _smokeProgram;
    private int _fireProgram;
    private int _scorchProgram;

    private int _depthCopyFbo;
    private int _depthCopyTex;
    private int _depthWidth;
    private int _depthHeight;

    private bool _initialized;
    private bool _disposed;

    private sealed class SmokeVolumeEntry : IDisposable
    {
        public int TextureId;
        public int VoxelUpdate;
        public int VoxelDataCount;
        public Vector3 BoundsMin;
        public Vector3 BoundsMax;
        public Vector3 Center;
        public float Fade;
        public float AgeSeconds;

        public void Dispose()
        {
            if (TextureId != 0)
            {
                GL.DeleteTexture(TextureId);
                TextureId = 0;
            }
        }
    }

    private readonly record struct InfernoPatchGpu(
        uint EntityId,
        int PatchIndex,
        Vector3 Position,
        Vector3 Normal,
        float Intensity,
        float AgeSeconds,
        float Seed);

    public bool HasActiveEffects => _smokeVolumes.Count > 0 || _firePatches.Count > 0;

    public void UpdateSmokes(IEnumerable<SmokeState> smokes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var activeIds = new HashSet<uint>();

        foreach (var smoke in smokes)
        {
            if (!smoke.HasDetonated || smoke.AgeSeconds >= SmokeLifetimeSeconds)
            {
                continue;
            }

            activeIds.Add(smoke.EntityId);
            var remaining = Math.Clamp(1f - (smoke.AgeSeconds / SmokeLifetimeSeconds), 0f, 1f);
            // Smooth bloom-in during first ~1.1s, smooth fade-out in last ~2.5s.
            var fadeIn = Math.Clamp(smoke.AgeSeconds / 1.1f, 0f, 1f);
            var fadeOut = Math.Clamp(remaining / 0.16f, 0f, 1f);
            var fade = fadeIn * fadeOut * fadeOut * (3f - 2f * fadeOut);

            var needsUpload = !_smokeVolumes.TryGetValue(smoke.EntityId, out var entry)
                || entry.VoxelUpdate != smoke.VoxelUpdate
                || entry.Center != smoke.DetonationPosition
                || entry.VoxelDataCount != smoke.VoxelData.Count;

            if (needsUpload)
            {
                entry?.Dispose();
                entry = BuildSmokeVolume(smoke);
                _smokeVolumes[smoke.EntityId] = entry;
            }

            entry!.Fade = fade;
            entry.AgeSeconds = smoke.AgeSeconds;
        }

        foreach (var id in _smokeVolumes.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        {
            _smokeVolumes[id].Dispose();
            _smokeVolumes.Remove(id);
        }
    }

    public void UpdateInfernos(IEnumerable<InfernoState> infernos)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _firePatches.Clear();

        foreach (var inferno in infernos)
        {
            if (inferno.LifetimeSeconds <= 0f || inferno.AgeSeconds >= inferno.LifetimeSeconds)
            {
                continue;
            }

            var remaining = Math.Clamp(1f - (inferno.AgeSeconds / inferno.LifetimeSeconds), 0f, 1f);
            var fadeIn = Math.Clamp(inferno.AgeSeconds / 0.35f, 0.35f, 1f);
            var fadeOut = Math.Clamp(remaining / 0.22f, 0f, 1f);
            var intensity = fadeIn * fadeOut;
            if (intensity <= 0.01f)
            {
                continue;
            }

            foreach (var patch in inferno.BurningPatches)
            {
                var normal = patch.BurnNormal.LengthSquared() > 1e-4f
                    ? Vector3.Normalize(patch.BurnNormal)
                    : Vector3.UnitZ;
                var seed = HashSeed(inferno.EntityId, patch.PatchIndex);
                _firePatches.Add(new InfernoPatchGpu(
                    inferno.EntityId,
                    patch.PatchIndex,
                    patch.Position,
                    normal,
                    intensity,
                    inferno.AgeSeconds,
                    seed));
            }
        }
    }

    public void Clear()
    {
        foreach (var entry in _smokeVolumes.Values)
        {
            entry.Dispose();
        }
        _smokeVolumes.Clear();
        _firePatches.Clear();
    }

    /// <summary>
    /// Renders active smokes and fires into <paramref name="mainFramebuffer"/> using its
    /// hardware depth buffer for occlusion and soft surface intersections.
    /// </summary>
    public void Render(Framebuffer mainFramebuffer, Camera camera)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!HasActiveEffects)
        {
            return;
        }

        // Save minimal GL state we modify.
        var prevDrawFbo = GL.GetInteger(GetPName.DrawFramebufferBinding);
        var prevReadFbo = GL.GetInteger(GetPName.ReadFramebufferBinding);
        var prevProgram = GL.GetInteger(GetPName.CurrentProgram);
        var prevVao = GL.GetInteger(GetPName.VertexArrayBinding);
        var prevDepthTest = GL.IsEnabled(EnableCap.DepthTest);
        var prevCullFace = GL.IsEnabled(EnableCap.CullFace);
        var prevBlend = GL.IsEnabled(EnableCap.Blend);
        var prevScissor = GL.IsEnabled(EnableCap.ScissorTest);
        var prevTexture = GL.GetInteger(GetPName.ActiveTexture);
        var srcRgb = GL.GetInteger(GetPName.BlendSrcRgb);
        var dstRgb = GL.GetInteger(GetPName.BlendDstRgb);
        var srcAlpha = GL.GetInteger(GetPName.BlendSrcAlpha);
        var dstAlpha = GL.GetInteger(GetPName.BlendDstAlpha);
        GL.GetBoolean(GetPName.DepthWritemask, out var prevDepthWrite);

        try
        {
            EnsureInitialized();
            var width = mainFramebuffer.Width;
            var height = mainFramebuffer.Height;
            EnsureDepthCopyTarget(width, height);
            // Blit scene depth from mainFramebuffer (handles MSAA 0/2/4/8 cleanly).
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, mainFramebuffer.FboHandle);
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _depthCopyFbo);
            GL.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit, BlitFramebufferFilter.Nearest);
            var blitErr = GL.GetError();
            if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
            {
                Console.Error.WriteLine($"[cs2shot:utility] smokes={_smokeVolumes.Count} firePatches={_firePatches.Count} fbo={mainFramebuffer.FboHandle} msaa={mainFramebuffer.NumSamples} blitErr={blitErr}");
            }

            // Bind main HDR framebuffer for compositing before post-process bloom + tone mapping.
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, mainFramebuffer.FboHandle);
            GL.Viewport(0, 0, width, height);
            GL.Disable(EnableCap.DepthTest);
            GL.DepthMask(false);
            GL.Disable(EnableCap.CullFace);
            GL.Disable(EnableCap.ScissorTest);
            GL.ColorMask(true, true, true, true);
            GL.Enable(EnableCap.Blend);
            GL.BindSampler(0, 0);
            GL.BindSampler(1, 0);

            var viewProj = camera.ViewProjectionMatrix;
            if (!Matrix4x4.Invert(viewProj, out var invViewProj))
            {
                return;
            }

            var camPos = camera.Location;
            var camRight = new Vector3(camera.BillboardMatrix.M11, camera.BillboardMatrix.M12, camera.BillboardMatrix.M13);
            var camUp = new Vector3(camera.BillboardMatrix.M21, camera.BillboardMatrix.M22, camera.BillboardMatrix.M23);
            if (camRight.LengthSquared() < 1e-4f) camRight = Vector3.UnitY;
            if (camUp.LengthSquared() < 1e-4f) camUp = Vector3.UnitZ;
            camRight = Vector3.Normalize(camRight);
            camUp = Vector3.Normalize(camUp);

            var clipDepthMode = GL.GetInteger((GetPName)0x935D); // GL_CLIP_DEPTH_MODE
            var depthZeroToOne = clipDepthMode == 0x935F ? 1f : 0f; // GL_ZERO_TO_ONE = 0x935F, GL_NEGATIVE_ONE_TO_ONE = 0x935E
            if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
            {
                var p = _firePatches.FirstOrDefault();
                var clip = Vector4.Transform(new Vector4(p.Position, 1f), viewProj);
                Console.Error.WriteLine($"[cs2shot:utility] clipDepthMode=0x{clipDepthMode:X} zeroToOne={depthZeroToOne} cam={camPos} patch0={p.Position} clip={clip} ndc={(clip.W != 0 ? new Vector3(clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W) : Vector3.Zero)}");
            }

            var resolution = new Vector2(width, height);
            // 1. Scorched ember ground glow quads (premultiplied alpha, hardware Reverse-Z depth test).
            if (_firePatches.Count > 0)
            {
                GL.Enable(EnableCap.DepthTest);
                GL.DepthFunc(DepthFunction.Gequal);
                GL.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                GL.UseProgram(_scorchProgram);
                SetMatrix4(_scorchProgram, "uViewProj", viewProj);
                SetMatrix4(_scorchProgram, "uInvViewProj", invViewProj);
                GL.Uniform2(GL.GetUniformLocation(_scorchProgram, "uResolution"), resolution.X, resolution.Y);
                GL.Uniform3(GL.GetUniformLocation(_scorchProgram, "uCamPos"), camPos.X, camPos.Y, camPos.Z);
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, _depthCopyTex);
                GL.Uniform1(GL.GetUniformLocation(_scorchProgram, "uDepthTex"), 0);
                GL.Uniform1(GL.GetUniformLocation(_scorchProgram, "uDepthZeroToOne"), depthZeroToOne);
                GL.BindVertexArray(_quadVao);

                foreach (var patch in _firePatches)
                {
                    var tangent = MathF.Abs(Vector3.Dot(patch.Normal, Vector3.UnitZ)) > 0.9f
                        ? Vector3.UnitX
                        : Vector3.UnitZ;
                    var right = Vector3.Normalize(Vector3.Cross(tangent, patch.Normal));
                    var forward = Vector3.Normalize(Vector3.Cross(patch.Normal, right));
                    var radius = 38f * (0.85f + 0.30f * patch.Seed);

                    GL.Uniform3(GL.GetUniformLocation(_scorchProgram, "uCenter"), patch.Position.X, patch.Position.Y, patch.Position.Z + patch.Normal.Z * 1.2f);
                    GL.Uniform3(GL.GetUniformLocation(_scorchProgram, "uRight"), right.X * radius, right.Y * radius, right.Z * radius);
                    GL.Uniform3(GL.GetUniformLocation(_scorchProgram, "uForward"), forward.X * radius, forward.Y * radius, forward.Z * radius);
                    GL.Uniform1(GL.GetUniformLocation(_scorchProgram, "uIntensity"), patch.Intensity);
                    GL.Uniform1(GL.GetUniformLocation(_scorchProgram, "uSeed"), patch.Seed);
                    GL.Uniform1(GL.GetUniformLocation(_scorchProgram, "uTime"), patch.AgeSeconds);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
                }
            }

            // 2. Soft procedural flame + drifting smoke-wisp billboards.
            if (_firePatches.Count > 0)
            {
                GL.Enable(EnableCap.DepthTest);
                GL.DepthFunc(DepthFunction.Gequal);
                // Sort back-to-front so soft smoke wisps and flame cores layer naturally.
                var sorted = _firePatches
                    .OrderByDescending(p => Vector3.DistanceSquared(p.Position, camPos))
                    .ToArray();

                GL.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                GL.UseProgram(_fireProgram);
                SetMatrix4(_fireProgram, "uViewProj", viewProj);
                SetMatrix4(_fireProgram, "uInvViewProj", invViewProj);
                GL.Uniform2(GL.GetUniformLocation(_fireProgram, "uResolution"), resolution.X, resolution.Y);
                GL.Uniform3(GL.GetUniformLocation(_fireProgram, "uCamPos"), camPos.X, camPos.Y, camPos.Z);
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, _depthCopyTex);
                GL.Uniform1(GL.GetUniformLocation(_fireProgram, "uDepthTex"), 0);
                GL.Uniform1(GL.GetUniformLocation(_fireProgram, "uDepthZeroToOne"), depthZeroToOne);
                GL.BindVertexArray(_quadVao);

                foreach (var patch in sorted)
                {
                    // Pass A: soft rising dark smoke wisp behind/above flame (mode = 1).
                    var smokePos = patch.Position + Vector3.UnitZ * 46f;
                    var smokeSize = 44f * (0.85f + 0.30f * Frac(patch.Seed * 7.31f));
                    DrawBillboard(_fireProgram, smokePos, camRight, Vector3.UnitZ, smokeSize, smokeSize * 1.15f, patch.Intensity, patch.AgeSeconds, patch.Seed + 13.7f, 1);

                    // Pass B: two layered flickering flame tongues (mode = 0).
                    var flameHeight = 56f * (0.82f + 0.36f * patch.Seed) * (0.65f + 0.35f * patch.Intensity);
                    var flameWidth = 30f * (0.85f + 0.30f * Frac(patch.Seed * 3.17f));
                    var baseCenter = patch.Position + Vector3.UnitZ * (flameHeight * 0.44f);
                    DrawBillboard(_fireProgram, baseCenter, camRight, Vector3.UnitZ, flameWidth, flameHeight, patch.Intensity, patch.AgeSeconds, patch.Seed, 0);

                    var offsetX = (Frac(patch.Seed * 11.3f) - 0.5f) * 14f;
                    var offsetY = (Frac(patch.Seed * 19.7f) - 0.5f) * 14f;
                    var subHeight = flameHeight * 0.78f;
                    var subCenter = patch.Position + new Vector3(offsetX, offsetY, subHeight * 0.44f);
                    DrawBillboard(_fireProgram, subCenter, camRight, Vector3.UnitZ, flameWidth * 0.85f, subHeight, patch.Intensity * 0.92f, patch.AgeSeconds + 1.3f, patch.Seed + 5.1f, 0);
                }
            }

            // 3. Volumetric raymarched smoke clouds (sorted back-to-front).
            if (_smokeVolumes.Count > 0)
            {
                GL.Disable(EnableCap.DepthTest);
                var sortedSmokes = _smokeVolumes.Values
                    .OrderByDescending(s => Vector3.DistanceSquared(s.Center, camPos))
                    .ToArray();

                GL.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                GL.UseProgram(_smokeProgram);
                var range = ValveResourceFormat.Renderer.Renderer.DepthRange.Scene;
                GL.Uniform2(GL.GetUniformLocation(_smokeProgram, "uDepthRange"), range.Near, range.Far);
                SetMatrix4(_smokeProgram, "uInvViewProj", invViewProj);
                GL.Uniform2(GL.GetUniformLocation(_smokeProgram, "uResolution"), resolution.X, resolution.Y);
                GL.Uniform3(GL.GetUniformLocation(_smokeProgram, "uCamPos"), camPos.X, camPos.Y, camPos.Z);
                GL.ActiveTexture(TextureUnit.Texture0);
                GL.BindTexture(TextureTarget.Texture2D, _depthCopyTex);
                GL.Uniform1(GL.GetUniformLocation(_smokeProgram, "uDepthTex"), 0);
                GL.Uniform1(GL.GetUniformLocation(_smokeProgram, "uDepthZeroToOne"), depthZeroToOne);
                GL.Uniform1(GL.GetUniformLocation(_smokeProgram, "uVolumeTex"), 1);
                GL.BindVertexArray(_fullscreenVao);

                foreach (var vol in sortedSmokes)
                {
                    if (vol.TextureId == 0 || vol.Fade <= 0.01f ||
                        !camera.ViewFrustum.Intersects(new AABB(vol.BoundsMin, vol.BoundsMax)))
                    {
                        continue;
                    }

                    GL.ActiveTexture(TextureUnit.Texture1);
                    GL.BindTexture(TextureTarget.Texture3D, vol.TextureId);
                    GL.Uniform3(GL.GetUniformLocation(_smokeProgram, "uBoundsMin"), vol.BoundsMin.X, vol.BoundsMin.Y, vol.BoundsMin.Z);
                    GL.Uniform3(GL.GetUniformLocation(_smokeProgram, "uBoundsMax"), vol.BoundsMax.X, vol.BoundsMax.Y, vol.BoundsMax.Z);
                    GL.Uniform1(GL.GetUniformLocation(_smokeProgram, "uFade"), vol.Fade);
                    GL.Uniform1(GL.GetUniformLocation(_smokeProgram, "uAge"), vol.AgeSeconds);
                    GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
                }
            }
            var endErr = GL.GetError();
            if (Environment.GetEnvironmentVariable("CS2SHOT_DIAG") == "1")
            {
                Console.Error.WriteLine($"[cs2shot:utility] endErr={endErr}");
            }
        }
        finally
        {
            GL.ActiveTexture((TextureUnit)prevTexture);
            GL.BlendFuncSeparate((BlendingFactorSrc)srcRgb, (BlendingFactorDest)dstRgb,
                (BlendingFactorSrc)srcAlpha, (BlendingFactorDest)dstAlpha);
            if (prevScissor) GL.Enable(EnableCap.ScissorTest);
            GL.BindVertexArray(prevVao);
            GL.UseProgram(prevProgram);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, prevReadFbo);
            GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, prevDrawFbo);
            GL.DepthMask(prevDepthWrite);
            if (prevDepthTest) GL.Enable(EnableCap.DepthTest); else GL.Disable(EnableCap.DepthTest);
            if (prevCullFace) GL.Enable(EnableCap.CullFace); else GL.Disable(EnableCap.CullFace);
            if (prevBlend) GL.Enable(EnableCap.Blend); else GL.Disable(EnableCap.Blend);
        }
    }

    private static void DrawBillboard(
        int program,
        Vector3 center,
        Vector3 rightAxis,
        Vector3 upAxis,
        float halfWidth,
        float halfHeight,
        float intensity,
        float time,
        float seed,
        int mode)
    {
        GL.Uniform3(GL.GetUniformLocation(program, "uCenter"), center.X, center.Y, center.Z);
        GL.Uniform3(GL.GetUniformLocation(program, "uRight"), rightAxis.X * halfWidth, rightAxis.Y * halfWidth, rightAxis.Z * halfWidth);
        GL.Uniform3(GL.GetUniformLocation(program, "uUp"), upAxis.X * halfHeight, upAxis.Y * halfHeight, upAxis.Z * halfHeight);
        GL.Uniform1(GL.GetUniformLocation(program, "uIntensity"), intensity);
        GL.Uniform1(GL.GetUniformLocation(program, "uTime"), time);
        GL.Uniform1(GL.GetUniformLocation(program, "uSeed"), seed);
        GL.Uniform1(GL.GetUniformLocation(program, "uMode"), mode);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
    }

    private static SmokeVolumeEntry BuildSmokeVolume(SmokeState smoke)
    {
        var grid = new float[VolumeSize * VolumeSize * VolumeSize];
        var decoded = SmokeVoxelDecoder.Decode(smoke.VoxelData, smoke.DetonationPosition, DefaultVoxelSize);

        if (decoded.Count > 0)
        {
            foreach (var v in decoded)
            {
                // Splat each decoded CS2 voxel as a soft radius-2.6 sphere so neighboring voxels fuse into a puffy cloud.
                var baseVal = Math.Clamp(v.Density, 0.35f, 1f);
                SplatSphere(grid, v.X, v.Y, v.Z, 2.75f, baseVal);
            }
        }
        else
        {
            // Fallback smooth spherical cloud centered in the 32x32x32 volume.
            SplatSphere(grid, 16f, 16f, 16f, 7.2f, 1.0f);
        }

        // One light separable box blur pass to eliminate any remaining voxel stepping.
        var blurred = Blur3D(grid);

        var bytes = new byte[blurred.Length];
        for (var i = 0; i < blurred.Length; i++)
        {
            bytes[i] = (byte)Math.Clamp((int)(blurred[i] * 255f), 0, 255);
        }

        var texId = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture3D, texId);
        GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
        GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        GL.TexImage3D(
            TextureTarget.Texture3D,
            0,
            PixelInternalFormat.R8,
            VolumeSize,
            VolumeSize,
            VolumeSize,
            0,
            PixelFormat.Red,
            PixelType.UnsignedByte,
            bytes);
        GL.BindTexture(TextureTarget.Texture3D, 0);

        var halfExtent = new Vector3(VolumeSize * 0.5f * DefaultVoxelSize);
        var boundsMin = smoke.DetonationPosition - halfExtent;
        var boundsMax = smoke.DetonationPosition + halfExtent;

        return new SmokeVolumeEntry
        {
            TextureId = texId,
            VoxelUpdate = smoke.VoxelUpdate,
            VoxelDataCount = smoke.VoxelData.Count,
            BoundsMin = boundsMin,
            BoundsMax = boundsMax,
            Center = smoke.DetonationPosition,
            Fade = 1f,
        };
    }

    private static void SplatSphere(float[] grid, float cx, float cy, float cz, float radius, float strength)
    {
        var minX = Math.Max(0, (int)MathF.Floor(cx - radius));
        var maxX = Math.Min(VolumeSize - 1, (int)MathF.Ceiling(cx + radius));
        var minY = Math.Max(0, (int)MathF.Floor(cy - radius));
        var maxY = Math.Min(VolumeSize - 1, (int)MathF.Ceiling(cy + radius));
        var minZ = Math.Max(0, (int)MathF.Floor(cz - radius));
        var maxZ = Math.Min(VolumeSize - 1, (int)MathF.Ceiling(cz + radius));

        var invR = 1f / radius;
        for (var z = minZ; z <= maxZ; z++)
        {
            for (var y = minY; y <= maxY; y++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var dx = (x - cx) * invR;
                    var dy = (y - cy) * invR;
                    var dz = (z - cz) * invR;
                    var d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 >= 1f) continue;

                    var falloff = 1f - d2;
                    var w = falloff * falloff * strength;
                    var idx = (z * VolumeSize * VolumeSize) + (y * VolumeSize) + x;
                    grid[idx] = MathF.Max(grid[idx], w);
                }
            }
        }
    }

    private static float[] Blur3D(float[] src)
    {
        var dst = new float[src.Length];
        for (var z = 0; z < VolumeSize; z++)
        {
            for (var y = 0; y < VolumeSize; y++)
            {
                for (var x = 0; x < VolumeSize; x++)
                {
                    var sum = 0f;
                    var count = 0;
                    for (var dz = -1; dz <= 1; dz++)
                    {
                        var nz = z + dz;
                        if (nz < 0 || nz >= VolumeSize) continue;
                        for (var dy = -1; dy <= 1; dy++)
                        {
                            var ny = y + dy;
                            if (ny < 0 || ny >= VolumeSize) continue;
                            for (var dx = -1; dx <= 1; dx++)
                            {
                                var nx = x + dx;
                                if (nx < 0 || nx >= VolumeSize) continue;
                                sum += src[(nz * VolumeSize * VolumeSize) + (ny * VolumeSize) + nx];
                                count++;
                            }
                        }
                    }

                    dst[(z * VolumeSize * VolumeSize) + (y * VolumeSize) + x] = count > 0 ? sum / count : 0f;
                }
            }
        }

        return dst;
    }

    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _fullscreenVao = GL.GenVertexArray();

        _quadVao = GL.GenVertexArray();
        _quadVbo = GL.GenBuffer();
        float[] quadVerts =
        [
            -1f, -1f,
             1f, -1f,
             1f,  1f,
            -1f, -1f,
             1f,  1f,
            -1f,  1f,
        ];
        GL.BindVertexArray(_quadVao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
        GL.BufferData(BufferTarget.ArrayBuffer, quadVerts.Length * sizeof(float), quadVerts, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 2 * sizeof(float), 0);
        GL.BindVertexArray(0);

        _smokeProgram = CompileProgram(FullscreenVert, SmokeFrag, "smoke");
        _fireProgram = CompileProgram(BillboardVert, FireFrag, "fire");
        _scorchProgram = CompileProgram(ScorchVert, ScorchFrag, "scorch");
    }

    private void EnsureDepthCopyTarget(int width, int height)
    {
        if (_depthCopyFbo != 0 && _depthWidth == width && _depthHeight == height)
        {
            return;
        }

        if (_depthCopyTex != 0) GL.DeleteTexture(_depthCopyTex);
        if (_depthCopyFbo != 0) GL.DeleteFramebuffer(_depthCopyFbo);

        _depthWidth = width;
        _depthHeight = height;

        _depthCopyTex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _depthCopyTex);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        GL.TexImage2D(
            TextureTarget.Texture2D,
            0,
            PixelInternalFormat.Depth32fStencil8,
            width,
            height,
            0,
            PixelFormat.DepthStencil,
            PixelType.Float32UnsignedInt248Rev,
            IntPtr.Zero);
        GL.BindTexture(TextureTarget.Texture2D, 0);

        _depthCopyFbo = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _depthCopyFbo);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, TextureTarget.Texture2D, _depthCopyTex, 0);
        GL.DrawBuffer(DrawBufferMode.None);
        GL.ReadBuffer(ReadBufferMode.None);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    private static int CompileProgram(string vertSrc, string fragSrc, string label)
    {
        var vs = CompileShader(ShaderType.VertexShader, vertSrc, $"{label}.vert");
        var fs = CompileShader(ShaderType.FragmentShader, fragSrc, $"{label}.frag");
        var prog = GL.CreateProgram();
        GL.AttachShader(prog, vs);
        GL.AttachShader(prog, fs);
        GL.LinkProgram(prog);
        GL.GetProgram(prog, GetProgramParameterName.LinkStatus, out var ok);
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
        if (ok == 0)
        {
            var info = GL.GetProgramInfoLog(prog);
            GL.DeleteProgram(prog);
            throw new InvalidOperationException($"Failed to link utility shader '{label}': {info}");
        }
        return prog;
    }

    private static int CompileShader(ShaderType type, string src, string label)
    {
        var shader = GL.CreateShader(type);
        GL.ShaderSource(shader, src);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out var ok);
        if (ok == 0)
        {
            var info = GL.GetShaderInfoLog(shader);
            GL.DeleteShader(shader);
            throw new InvalidOperationException($"Failed to compile utility shader '{label}': {info}");
        }
        return shader;
    }

    private static void SetMatrix4(int program, string name, Matrix4x4 m)
    {
        var loc = GL.GetUniformLocation(program, name);
        if (loc < 0) return;
        Span<float> data =
        [
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44,
        ];
        GL.UniformMatrix4(loc, 1, false, ref data[0]);
    }

    private static float HashSeed(uint entityId, int patchIndex)
    {
        var h = (entityId * 73856093u) ^ ((uint)patchIndex * 19349663u);
        h ^= h >> 13;
        h *= 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFu) / 65535f;
    }

    private static float Frac(float x) => x - MathF.Floor(x);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Clear();

        if (_smokeProgram != 0) GL.DeleteProgram(_smokeProgram);
        if (_fireProgram != 0) GL.DeleteProgram(_fireProgram);
        if (_scorchProgram != 0) GL.DeleteProgram(_scorchProgram);
        if (_fullscreenVao != 0) GL.DeleteVertexArray(_fullscreenVao);
        if (_quadVao != 0) GL.DeleteVertexArray(_quadVao);
        if (_quadVbo != 0) GL.DeleteBuffer(_quadVbo);
        if (_depthCopyTex != 0) GL.DeleteTexture(_depthCopyTex);
        if (_depthCopyFbo != 0) GL.DeleteFramebuffer(_depthCopyFbo);
    }

    private const string FullscreenVert = """
        #version 330 core
        out vec2 vUv;
        void main() {
            vec2 pos = vec2((gl_VertexID == 1) ? 3.0 : -1.0, (gl_VertexID == 2) ? 3.0 : -1.0);
            vUv = pos * 0.5 + 0.5;
            gl_Position = vec4(pos, 0.0, 1.0);
        }
        """;

    private const string SmokeFrag = """
        #version 330 core
        in vec2 vUv;
        out vec4 fragColor;

        uniform mat4 uInvViewProj;
        uniform vec2 uResolution;
        uniform vec3 uCamPos;
        uniform vec3 uBoundsMin;
        uniform vec3 uBoundsMax;
        uniform float uFade;
        uniform float uAge;
        uniform vec2 uDepthRange;
        uniform sampler2D uDepthTex;
        uniform float uDepthZeroToOne;
        uniform sampler3D uVolumeTex;

        float hash31(vec3 p) {
            p = fract(p * 0.1031);
            p += dot(p, p.yzx + 33.33);
            return fract((p.x + p.y) * p.z);
        }

        float noise3(vec3 x) {
            vec3 i = floor(x);
            vec3 f = fract(x);
            f = f * f * (3.0 - 2.0 * f);
            return mix(
                mix(mix(hash31(i + vec3(0,0,0)), hash31(i + vec3(1,0,0)), f.x),
                    mix(hash31(i + vec3(0,1,0)), hash31(i + vec3(1,1,0)), f.x), f.y),
                mix(mix(hash31(i + vec3(0,0,1)), hash31(i + vec3(1,0,1)), f.x),
                    mix(hash31(i + vec3(0,1,1)), hash31(i + vec3(1,1,1)), f.x), f.y),
                f.z);
        }

        float fbm3(vec3 p) {
            float v = 0.0;
            float a = 0.5;
            for (int i = 0; i < 4; i++) {
                v += a * noise3(p);
                p = p * 2.07 + vec3(13.1, 7.7, 3.3);
                a *= 0.5;
            }
            return v;
        }

        vec2 intersectBox(vec3 ro, vec3 rd, vec3 bmin, vec3 bmax) {
            vec3 invD = 1.0 / rd;
            vec3 t0 = (bmin - ro) * invD;
            vec3 t1 = (bmax - ro) * invD;
            vec3 tmin = min(t0, t1);
            vec3 tmax = max(t0, t1);
            float enter = max(max(tmin.x, tmin.y), tmin.z);
            float exit = min(min(tmax.x, tmax.y), tmax.z);
            return vec2(enter, exit);
        }

        float sampleDensity(vec3 worldPos) {
            vec3 size = uBoundsMax - uBoundsMin;
            vec3 uvw = (worldPos - uBoundsMin) / size;
            if (any(lessThan(uvw, vec3(0.0))) || any(greaterThan(uvw, vec3(1.0)))) {
                return 0.0;
            }
            // Organic billowing displacement so voxel edges dissolve into natural smoke puffs.
            worldPos -= vec3(2.0, 1.0, 9.0) * uAge;
            vec3 warp = vec3(
                fbm3(worldPos * 0.015),
                fbm3(worldPos * 0.015 + vec3(5.2, 1.3, 2.8)),
                fbm3(worldPos * 0.015 + vec3(1.7, 9.2, 4.1))
            ) - 0.5;
            vec3 warpedUvw = clamp(uvw + warp * 0.085, vec3(0.0), vec3(1.0));
            float base = texture(uVolumeTex, warpedUvw).r;
            if (base <= 0.005) {
                return 0.0;
            }
            float detail = fbm3(worldPos * 0.028 + vec3(0.0, 0.0, 3.7));
            float d = base * smoothstep(0.20, 0.85, detail + base * 0.45);
            return d * uFade;
        }

        void main() {
            vec2 ndc = vUv * 2.0 - 1.0;
            float sceneDepth = texture(uDepthTex, vUv).r;
            // VRF reserves the outer depth intervals for sky and viewmodels.
            sceneDepth = clamp((sceneDepth - uDepthRange.x) / (uDepthRange.y - uDepthRange.x), 0.0, 1.0);

            // Reverse-Z [0..1] depth reconstruction using VRF's projection.
            vec4 farPt = uInvViewProj * vec4(ndc, 0.0001, 1.0);
            vec3 rayDir = normalize(farPt.xyz / farPt.w - uCamPos);

            float sceneNdcZ = uDepthZeroToOne > 0.5 ? sceneDepth : (sceneDepth * 2.0 - 1.0);
            float sceneDist = 1e6;
            if (sceneDepth > 1e-6) {
                vec4 worldHit = uInvViewProj * vec4(ndc, sceneNdcZ, 1.0);
                sceneDist = length(worldHit.xyz / worldHit.w - uCamPos);
            }

            vec2 hit = intersectBox(uCamPos, rayDir, uBoundsMin, uBoundsMax);
            float tStart = max(hit.x, 0.0);
            float tEnd = min(hit.y, sceneDist);
            if (tEnd <= tStart) {
                discard;
            }

            const int STEPS = 48;
            float stepLen = (tEnd - tStart) / float(STEPS);
            float jitter = hash31(vec3(gl_FragCoord.xy, 0.37));
            vec3 sunDir = normalize(vec3(0.45, -0.35, 0.82));

            vec3 accumColor = vec3(0.0);
            float transmittance = 1.0;

            for (int i = 0; i < STEPS; i++) {
                float t = tStart + (float(i) + jitter) * stepLen;
                vec3 p = uCamPos + rayDir * t;
                float dens = sampleDensity(p);
                if (dens <= 0.002) {
                    continue;
                }

                // Soft intersection against scene geometry (floors, walls, crates, players).
                float depthFade = smoothstep(0.0, 28.0, sceneDist - t);
                dens *= depthFade;

                // Quick directional self-shadowing (3 steps toward sun).
                float shadowDens = 0.0;
                shadowDens += sampleDensity(p + sunDir * 24.0);
                shadowDens += sampleDensity(p + sunDir * 52.0);
                shadowDens += sampleDensity(p + sunDir * 88.0);
                float lightTrans = exp(-shadowDens * 1.15);

                // CS2-style neutral warm-sunlit top / cool slate shadowed underside.
                vec3 ambient = mix(vec3(0.38, 0.41, 0.45), vec3(0.60, 0.63, 0.67), smoothstep(0.0, 1.0, (p.z - uBoundsMin.z) / (uBoundsMax.z - uBoundsMin.z)));
                vec3 sunLight = vec3(1.15, 1.11, 1.02) * lightTrans;
                float billow = fbm3(p * 0.035 - vec3(0.0, 0.0, uAge * 0.315));
                vec3 sampleColor = ambient * (0.45 + billow) + sunLight * 0.68;

                float alpha = 1.0 - exp(-dens * stepLen * 0.055);
                accumColor += transmittance * sampleColor * alpha;
                transmittance *= (1.0 - alpha);

                if (transmittance < 0.015) {
                    break;
                }
            }

            float finalAlpha = clamp(1.0 - transmittance, 0.0, 1.0);
            if (finalAlpha <= 0.004) {
                discard;
            }
            fragColor = vec4(accumColor * 0.105, finalAlpha);
        }
        """;

    private const string BillboardVert = """
        #version 330 core
        layout(location = 0) in vec2 aCorner;
        uniform mat4 uViewProj;
        uniform vec3 uCenter;
        uniform vec3 uRight;
        uniform vec3 uUp;
        out vec2 vLocal;
        out vec3 vWorldPos;
        void main() {
            vLocal = aCorner;
            vWorldPos = uCenter + uRight * aCorner.x + uUp * aCorner.y;
            gl_Position = uViewProj * vec4(vWorldPos, 1.0);
        }
        """;

    private const string FireFrag = """
        #version 330 core
        in vec2 vLocal;
        in vec3 vWorldPos;
        out vec4 fragColor;

        uniform mat4 uInvViewProj;
        uniform vec2 uResolution;
        uniform vec3 uCamPos;
        uniform sampler2D uDepthTex;
        uniform float uDepthZeroToOne;
        uniform float uIntensity;
        uniform float uTime;
        uniform float uSeed;
        uniform int uMode; // 0 = flame, 1 = smoke wisp

        float hash21(vec2 p) {
            p = fract(p * vec2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return fract(p.x * p.y);
        }

        float noise2(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            float a = hash21(i);
            float b = hash21(i + vec2(1.0, 0.0));
            float c = hash21(i + vec2(0.0, 1.0));
            float d = hash21(i + vec2(1.0, 1.0));
            return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
        }

        float fbm2(vec2 p) {
            float v = 0.0;
            float a = 0.5;
            for (int i = 0; i < 4; i++) {
                v += a * noise2(p);
                p = p * 2.04 + vec2(1.7, 9.2);
                a *= 0.5;
            }
            return v;
        }

        float computeDepthFade() {
            vec2 uv = gl_FragCoord.xy / uResolution;
            float sceneDepth = texture(uDepthTex, uv).r;
            if (sceneDepth <= 1e-6) return 1.0;
            // Hardware Reverse-Z depth test handles hard occlusion; gently soften near surfaces.
            float dz = gl_FragCoord.z - sceneDepth;
            return smoothstep(-0.002, 0.004, dz);
        }

        void main() {
            float depthFade = computeDepthFade();
            if (depthFade <= 0.004) discard;

            if (uMode == 1) {
                // Soft rising dark-gray smoke wisp above the flames.
                float r = length(vLocal * vec2(1.0, 0.92));
                float n = fbm2(vLocal * 2.4 + vec2(uSeed * 9.1, -uTime * 0.45));
                float mask = smoothstep(0.95, 0.15, r + (n - 0.5) * 0.48);
                float alpha = mask * 0.30 * uIntensity * depthFade;
                if (alpha <= 0.004) discard;
                vec3 smokeCol = mix(vec3(0.08, 0.075, 0.07), vec3(0.24, 0.22, 0.20), n);
                fragColor = vec4(smokeCol * alpha, alpha);
                return;
            }

            // Flame mode: vLocal.y in [-1..1] (bottom to tip).
            float y = vLocal.y * 0.5 + 0.5;
            float x = vLocal.x;

            // Taper width smoothly toward the tip + sway with fBM turbulence.
            vec2 nCoord = vec2(x * 2.6 + uSeed * 17.3, y * 3.1 - uTime * 2.2);
            float n1 = fbm2(nCoord);
            float n2 = fbm2(nCoord * 1.9 + vec2(4.2, -uTime * 3.0));
            float sway = (n1 - 0.5) * 0.65 * y;

            float width = mix(0.88, 0.08, pow(y, 0.82));
            float dist = abs(x - sway) / max(width, 0.06);

            float flameMask = (1.0 - smoothstep(0.20, 1.02, dist + (n2 - 0.5) * 0.65));
            // Smooth bottom grounding & soft wispy tip erosion.
            flameMask *= smoothstep(0.0, 0.14, y);
            flameMask *= smoothstep(1.0, 0.22, y + (n1 - 0.5) * 0.42);
            flameMask *= uIntensity * depthFade;

            if (flameMask <= 0.008) discard;

            // Blackbody-inspired HDR color ramp (bloom-friendly hot core).
            float heat = clamp(flameMask * 1.25 + (1.0 - y) * 0.35 + (n2 - 0.5) * 0.25, 0.0, 1.4);
            vec3 col = mix(vec3(0.75, 0.10, 0.02), vec3(1.65, 0.48, 0.05), smoothstep(0.15, 0.55, heat));
            col = mix(col, vec3(2.85, 1.65, 0.32), smoothstep(0.55, 0.92, heat));
            col = mix(col, vec3(3.40, 2.95, 1.85), smoothstep(0.92, 1.32, heat));

            float alpha = clamp(flameMask * 1.15, 0.0, 0.94);
            fragColor = vec4(col * alpha, alpha);
        }
        """;

    private const string ScorchVert = """
        #version 330 core
        layout(location = 0) in vec2 aCorner;
        uniform mat4 uViewProj;
        uniform vec3 uCenter;
        uniform vec3 uRight;
        uniform vec3 uForward;
        out vec2 vLocal;
        out vec3 vWorldPos;
        void main() {
            vLocal = aCorner;
            vWorldPos = uCenter + uRight * aCorner.x + uForward * aCorner.y;
            gl_Position = uViewProj * vec4(vWorldPos, 1.0);
        }
        """;

    private const string ScorchFrag = """
        #version 330 core
        in vec2 vLocal;
        in vec3 vWorldPos;
        out vec4 fragColor;

        uniform mat4 uInvViewProj;
        uniform vec2 uResolution;
        uniform vec3 uCamPos;
        uniform sampler2D uDepthTex;
        uniform float uDepthZeroToOne;
        uniform float uIntensity;
        uniform float uSeed;
        uniform float uTime;

        float hash21(vec2 p) {
            p = fract(p * vec2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return fract(p.x * p.y);
        }

        float noise2(vec2 p) {
            vec2 i = floor(p);
            vec2 f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            return mix(
                mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
                mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x),
                f.y);
        }

        float fbm2(vec2 p) {
            float v = 0.0;
            float a = 0.5;
            for (int i = 0; i < 4; i++) {
                v += a * noise2(p);
                p = p * 2.1 + vec2(3.1, 7.7);
                a *= 0.5;
            }
            return v;
        }

        void main() {
            // Hardware Reverse-Z depth test (Gequal) handles floor/wall occlusion accurately.
            float r = length(vLocal);
            float n = fbm2(vLocal * 2.8 + vec2(uSeed * 11.7, uTime * 0.15));
            float radial = smoothstep(1.0, 0.18, r + (n - 0.5) * 0.35);
            if (radial <= 0.006) discard;

            // Charred outer scorch transitioning into glowing ember cracks near center.
            float ember = smoothstep(0.42, 0.80, n) * smoothstep(0.85, 0.12, r) * uIntensity;
            vec3 scorchCol = vec3(0.05, 0.04, 0.03);
            vec3 emberCol = mix(vec3(1.1, 0.22, 0.02), vec3(2.4, 0.95, 0.14), smoothstep(0.3, 0.9, ember));
            vec3 col = mix(scorchCol, emberCol, ember);

            float alpha = clamp(radial * (0.48 + 0.38 * ember) * max(uIntensity, 0.25), 0.0, 0.88);
            fragColor = vec4(col * alpha, alpha);
        }
        """;
}
