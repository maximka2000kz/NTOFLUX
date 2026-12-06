using System;
using RadiationSim.Core;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace RadiationSim.Simulation
{
    /// <summary>
    /// High-throughput GPU Hardware Instancing renderer (Graphics.RenderMeshInstanced)
    /// paired with a Burst-compiled parallel matrix builder. Zero built-in ParticleSystem usage.
    /// </summary>
    public sealed class RadiationParticleRenderer : IDisposable
    {
        private const int BatchSize = 1023;

        private readonly Mesh _sphereMesh;
        private readonly Material _instancedMaterial;
        private readonly Vector4[] _batchBaseColors = new Vector4[BatchSize];
        private readonly Vector4[] _batchEmitColors = new Vector4[BatchSize];
        private readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();

        private NativeArray<ParticleState> _nativeParticles;
        private NativeArray<Matrix4x4> _nativeMatrices;
        private NativeArray<Vector4> _nativeBaseColors;
        private NativeArray<Vector4> _nativeEmitColors;

        private static readonly int BaseColorProp = Shader.PropertyToID("_BaseColor");
        private static readonly int EmitColorProp = Shader.PropertyToID("_EmissionColor");

        [BurstCompile]
        private struct PackParticleRenderDataJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<ParticleState> Particles;
            [WriteOnly] public NativeArray<Matrix4x4> Matrices;
            [WriteOnly] public NativeArray<Vector4> BaseColors;
            [WriteOnly] public NativeArray<Vector4> EmitColors;

            public void Execute(int i)
            {
                ParticleState p = Particles[i];
                float lifeFrac = p.MaxLifetime > 0.001f ? Mathf.Clamp01(1f - p.Age / p.MaxLifetime) : 0f;
                float intensity = Mathf.Clamp01(p.EffectiveIntensity);
                float scale = p.Radius * 2f * Mathf.Lerp(0.45f, 1.25f, Mathf.Sqrt(intensity)) * Mathf.Lerp(0.35f, 1.0f, Mathf.Min(1f, lifeFrac * 2.5f));

                Matrices[i] = new Matrix4x4(
                    new Vector4(scale, 0f, 0f, 0f),
                    new Vector4(0f, scale, 0f, 0f),
                    new Vector4(0f, 0f, scale, 0f),
                    new Vector4(p.Position.x, p.Position.y, p.Position.z, 1f));

                Vector4 baseCol;
                Vector4 emitCol;
                if (p.IsSecondary)
                {
                    // Warm amber-orange secondary radiation emitted by activated graphite rod
                    baseCol = new Vector4(1.0f, 0.52f, 0.08f, Mathf.Lerp(0.25f, 0.96f, intensity) * lifeFrac);
                    emitCol = new Vector4(1.4f, 0.68f, 0.08f, 1.0f) * (intensity * 1.3f);
                }
                else
                {
                    // Primary radiation: cyan-electric -> cool teal when thermalized in moderator
                    float tTherm = Mathf.Clamp01(p.Thermalization);
                    float r = Mathf.Lerp(0.18f, 0.10f, tTherm);
                    float g = Mathf.Lerp(0.88f, 0.96f, tTherm);
                    float b = Mathf.Lerp(1.00f, 0.58f, tTherm);
                    float alpha = Mathf.Lerp(0.22f, 0.98f, intensity) * Mathf.Min(1f, lifeFrac * 2.2f);
                    baseCol = new Vector4(r, g, b, alpha);
                    emitCol = new Vector4(r * 1.2f, g * 1.25f, b * 1.25f, 1.0f) * (0.35f + intensity * 1.45f);
                }

                BaseColors[i] = baseCol;
                EmitColors[i] = emitCol;
            }
        }

        public RadiationParticleRenderer(Material instancedMaterial)
        {
            _instancedMaterial = instancedMaterial;
            if (_instancedMaterial != null && !_instancedMaterial.enableInstancing)
                _instancedMaterial.enableInstancing = true;
            _sphereMesh = BuildProceduralSphereMesh(8, 6);

            _nativeParticles = new NativeArray<ParticleState>(SimulationCore.MaxParticles, Allocator.Persistent);
            _nativeMatrices = new NativeArray<Matrix4x4>(SimulationCore.MaxParticles, Allocator.Persistent);
            _nativeBaseColors = new NativeArray<Vector4>(SimulationCore.MaxParticles, Allocator.Persistent);
            _nativeEmitColors = new NativeArray<Vector4>(SimulationCore.MaxParticles, Allocator.Persistent);
        }

        public void Render(SimulationCore core)
        {
            int count = core.ActiveParticleCount;
            if (count <= 0 || _instancedMaterial == null) return;

            ReadOnlySpan<ParticleState> particles = core.GetActiveParticlesSpan();
            particles.CopyTo(_nativeParticles.AsSpan().Slice(0, count));

            var job = new PackParticleRenderDataJob
            {
                Particles = _nativeParticles,
                Matrices = _nativeMatrices,
                BaseColors = _nativeBaseColors,
                EmitColors = _nativeEmitColors
            };
            JobHandle handle = job.Schedule(count, 128);
            handle.Complete();

            var rp = new RenderParams(_instancedMaterial)
            {
                worldBounds = new Bounds(Vector3.zero, new Vector3(120f, 60f, 120f)),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                matProps = _mpb
            };

            int offset = 0;
            while (offset < count)
            {
                int batchCount = Mathf.Min(BatchSize, count - offset);
                NativeArray<Vector4>.Copy(_nativeBaseColors, offset, _batchBaseColors, 0, batchCount);
                NativeArray<Vector4>.Copy(_nativeEmitColors, offset, _batchEmitColors, 0, batchCount);

                _mpb.SetVectorArray(BaseColorProp, _batchBaseColors);
                _mpb.SetVectorArray(EmitColorProp, _batchEmitColors);

                Graphics.RenderMeshInstanced(rp, _sphereMesh, 0, _nativeMatrices, batchCount, offset);
                offset += batchCount;
            }
        }

        private static Mesh BuildProceduralSphereMesh(int lonSegments, int latSegments)
        {
            var mesh = new Mesh { name = "InstancedRadiationParticleMesh" };
            int vertCount = (lonSegments + 1) * (latSegments + 1);
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];

            int idx = 0;
            for (int lat = 0; lat <= latSegments; lat++)
            {
                float v = (float)lat / latSegments;
                float phi = v * Mathf.PI;
                float sinPhi = Mathf.Sin(phi);
                float cosPhi = Mathf.Cos(phi);

                for (int lon = 0; lon <= lonSegments; lon++)
                {
                    float u = (float)lon / lonSegments;
                    float theta = u * Mathf.PI * 2f;
                    var dir = new Vector3(sinPhi * Mathf.Cos(theta), cosPhi, sinPhi * Mathf.Sin(theta));
                    verts[idx] = dir * 0.5f;
                    norms[idx] = dir;
                    idx++;
                }
            }

            int triCount = lonSegments * latSegments * 6;
            var tris = new int[triCount];
            int t = 0;
            for (int lat = 0; lat < latSegments; lat++)
            {
                for (int lon = 0; lon < lonSegments; lon++)
                {
                    int current = lat * (lonSegments + 1) + lon;
                    int next = current + lonSegments + 1;

                    tris[t++] = current;
                    tris[t++] = next;
                    tris[t++] = current + 1;

                    tris[t++] = current + 1;
                    tris[t++] = next;
                    tris[t++] = next + 1;
                }
            }

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        public void Dispose()
        {
            if (_nativeParticles.IsCreated) _nativeParticles.Dispose();
            if (_nativeMatrices.IsCreated) _nativeMatrices.Dispose();
            if (_nativeBaseColors.IsCreated) _nativeBaseColors.Dispose();
            if (_nativeEmitColors.IsCreated) _nativeEmitColors.Dispose();
            if (_sphereMesh != null) UnityEngine.Object.Destroy(_sphereMesh);
        }
    }
}
