using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace RadiationSim.Core
{
    /// <summary>
    /// Pure C# mathematical physics core for individual radiation particle tracking.
    /// Zero MonoBehaviour / ParticleSystem / UI coupling.
    /// </summary>
    public sealed class SimulationCore
    {
        public const int MaxParticles = 8192;

        private readonly ParticleState[] _particles = new ParticleState[MaxParticles];
        private int _activeCount = 0;

        private readonly List<IRadiationInteractable> _interactables = new List<IRadiationInteractable>(64);
        private readonly List<ISecondaryEmissionSource> _secondarySources = new List<ISecondaryEmissionSource>(16);
        private readonly List<IMagneticFieldSource> _magnets = new List<IMagneticFieldSource>(16);

        private struct HitCandidate
        {
            public IRadiationInteractable Obj;
            public SegmentHit Hit;
        }
        private readonly List<HitCandidate> _candidates = new List<HitCandidate>(32);

        private readonly System.Random _rng = new System.Random(1337);
        private readonly Stopwatch _stepWatch = new Stopwatch();

        private float _primaryEmitAccumulator = 0f;
        private int _nextObjectId = 1;

        public EmitterConfig Emitter { get; } = new EmitterConfig();
        public int ActiveParticleCount => _activeCount;
        public int ObjectCount => _interactables.Count;
        public float LastStepMs { get; private set; }

        public event Action<ISecondaryEmissionSource> OnSecondaryEmitterActivated;

        public ReadOnlySpan<ParticleState> GetActiveParticlesSpan() => new ReadOnlySpan<ParticleState>(_particles, 0, _activeCount);

        public int AllocateId() => _nextObjectId++;

        public void RegisterInteractable(IRadiationInteractable item)
        {
            if (item == null || _interactables.Contains(item)) return;
            _interactables.Add(item);
            if (item is ISecondaryEmissionSource sec)
                _secondarySources.Add(sec);
            if (item is IMagneticFieldSource mag)
                _magnets.Add(mag);
        }

        public void UnregisterInteractable(int id)
        {
            for (int i = _interactables.Count - 1; i >= 0; i--)
            {
                if (_interactables[i].Id == id)
                {
                    if (_interactables[i] is ISecondaryEmissionSource sec)
                        _secondarySources.Remove(sec);
                    if (_interactables[i] is IMagneticFieldSource mag)
                        _magnets.Remove(mag);

                    _interactables.RemoveAt(i);
                    break;
                }
            }
        }

        public IRadiationInteractable FindInteractable(int id)
        {
            for (int i = 0; i < _interactables.Count; i++)
                if (_interactables[i].Id == id) return _interactables[i];
            return null;
        }

        public void ClearAllInteractables()
        {
            _interactables.Clear();
            _secondarySources.Clear();
            _magnets.Clear();
        }

        public void ClearParticlesAndResetStates()
        {
            _activeCount = 0;
            _primaryEmitAccumulator = 0f;
            for (int i = 0; i < _interactables.Count; i++)
                _interactables[i].ResetState();
        }

        public void Step(float dt)
        {
            if (dt <= 0f) return;

            _stepWatch.Restart();

            _primaryEmitAccumulator += Emitter.EmissionRate * dt;
            int toSpawn = Mathf.Min((int)_primaryEmitAccumulator, 200);
            if (toSpawn > 0)
            {
                _primaryEmitAccumulator -= toSpawn;
                Vector3 muzzle = Emitter.MuzzleWorldPosition;
                Vector3 forward = Emitter.ForwardDirection;
                for (int i = 0; i < toSpawn; i++)
                {
                    SpawnPrimaryParticle(muzzle, forward);
                }
            }

            for (int s = 0; s < _secondarySources.Count; s++)
            {
                ISecondaryEmissionSource rod = _secondarySources[s];
                if (rod.IsActivated && !rod.ActivationNotified)
                {
                    rod.ActivationNotified = true;
                    OnSecondaryEmitterActivated?.Invoke(rod);
                }

                if (!rod.IsEmittingSecondary) continue;

                rod.EmitAccumulator += rod.SecondaryEmissionRate * dt;
                int secSpawn = Mathf.Min((int)rod.EmitAccumulator, 100);
                if (secSpawn > 0)
                {
                    rod.EmitAccumulator -= secSpawn;
                    Vector3 secOrigin = rod.SecondaryEmitOrigin;
                    for (int k = 0; k < secSpawn; k++)
                    {
                        SpawnSecondaryParticle(secOrigin, rod.SecondarySpeed, rod.SecondaryBaseLifetime);
                    }
                }
            }

            float refR2 = Mathf.Max(0.25f, Emitter.InverseSquareRefDist * Emitter.InverseSquareRefDist);
            bool hasMagnets = _magnets.Count > 0;

            int iParticle = 0;
            while (iParticle < _activeCount)
            {
                ref ParticleState p = ref _particles[iParticle];

                float energyDecayRate = 1f + 0.35f * (1f - Mathf.Clamp01(p.IntrinsicIntensity));
                p.Age += dt * energyDecayRate;

                if (!p.IsAlive || p.Age >= p.MaxLifetime)
                {
                    RemoveParticleAt(iParticle);
                    continue;
                }

                if (hasMagnets)
                {
                    Vector3 totalB = Vector3.zero;
                    for (int m = 0; m < _magnets.Count; m++)
                    {
                        if (_magnets[m].IsEnabled)
                            _magnets[m].AccumulateMagneticField(p.Position, ref totalB);
                    }

                    if (totalB.sqrMagnitude > 1e-8f)
                    {
                        p.Velocity = MathHelpers.ApplyLorentzMagneticStep(p.Velocity, p.Charge, totalB, dt);
                    }
                }

                float distSq = (p.Position - p.Origin).sqrMagnitude;
                p.EffectiveIntensity = p.IntrinsicIntensity * (refR2 / (refR2 + distSq));

                float remDt = dt;
                for (int sub = 0; sub < 2 && p.IsAlive && remDt > 1e-5f; sub++)
                {
                    Vector3 p0 = p.Position;
                    Vector3 p1 = p0 + p.Velocity * remDt;
                    bool redirected = false;

                    _candidates.Clear();
                    for (int o = 0; o < _interactables.Count; o++)
                    {
                        var obj = _interactables[o];
                        if (!obj.IsEnabled) continue;
                        if (obj.TryGetSegmentHit(p0, p1, out SegmentHit hit))
                        {
                            _candidates.Add(new HitCandidate { Obj = obj, Hit = hit });
                        }
                    }

                    for (int a = 1; a < _candidates.Count; a++)
                    {
                        HitCandidate key = _candidates[a];
                        int b = a - 1;
                        while (b >= 0 && _candidates[b].Hit.TEnter > key.Hit.TEnter)
                        {
                            _candidates[b + 1] = _candidates[b];
                            b--;
                        }
                        _candidates[b + 1] = key;
                    }

                    for (int c = 0; c < _candidates.Count; c++)
                    {
                        HitCandidate cand = _candidates[c];
                        if (cand.Obj.TryProcessSegment(ref p, p0, p1, in cand.Hit, remDt, out Vector3 nextPos, out Vector3 nextVel, out float remFrac))
                        {
                            p.Position = nextPos;
                            p.Velocity = nextVel;
                            remDt *= remFrac;
                            redirected = true;
                            break;
                        }
                        if (!p.IsAlive) break;
                    }

                    if (!redirected)
                    {
                        p.Position = p1;
                        remDt = 0f;
                    }
                }

                if (!p.IsAlive || p.Position.y < -0.5f || p.Position.sqrMagnitude > 2500f)
                {
                    RemoveParticleAt(iParticle);
                    continue;
                }

                iParticle++;
            }

            _stepWatch.Stop();
            LastStepMs = (float)_stepWatch.Elapsed.TotalMilliseconds;
        }

        private void SpawnPrimaryParticle(Vector3 origin, Vector3 forward)
        {
            if (_activeCount >= MaxParticles) return;

            Vector3 dir;
            switch (Emitter.Mode)
            {
                case EmitterMode.Omnidirectional:
                    dir = MathHelpers.SampleUniformSphere(_rng);
                    break;
                case EmitterMode.Conical:
                    dir = MathHelpers.SampleConeDirection(forward, Emitter.ConeHalfAngleDeg, _rng);
                    break;
                default:
                    dir = MathHelpers.SampleConeDirection(forward, Emitter.BeamDivergenceDeg, _rng);
                    break;
            }

            float jitter = 1f + (float)(_rng.NextDouble() * 2.0 - 1.0) * Emitter.LifetimeVariance;
            float speedFactor = 0.94f + 0.12f * (float)_rng.NextDouble();
            float speed = Emitter.InitialSpeed * speedFactor;
            float dynamicLife = Mathf.Max(0.3f, Emitter.BaseLifetime * jitter * Mathf.Lerp(0.88f, 1.16f, Mathf.InverseLerp(0.94f, 1.06f, speedFactor)));

            _particles[_activeCount++] = new ParticleState
            {
                Position = origin,
                Velocity = dir * speed,
                Origin = origin,
                Charge = Emitter.ParticleCharge,
                IntrinsicIntensity = Emitter.BaseIntensity,
                EffectiveIntensity = Emitter.BaseIntensity,
                Age = 0f,
                MaxLifetime = dynamicLife,
                InitialSpeed = speed,
                Thermalization = 0f,
                Radius = 0.068f,
                IsSecondary = false,
                IsAlive = true,
                LastMirrorId = -1
            };
        }

        private void SpawnSecondaryParticle(Vector3 origin, float baseSpeed, float baseLife)
        {
            if (_activeCount >= MaxParticles) return;

            Vector3 dir = MathHelpers.SampleUniformSphere(_rng);
            float jitter = 1f + (float)(_rng.NextDouble() * 2.0 - 1.0) * 0.30f;
            float speed = baseSpeed * (0.85f + 0.30f * (float)_rng.NextDouble());

            _particles[_activeCount++] = new ParticleState
            {
                Position = origin + dir * 0.26f,
                Velocity = dir * speed,
                Origin = origin,
                Charge = Emitter.ParticleCharge,
                IntrinsicIntensity = 0.95f,
                EffectiveIntensity = 0.95f,
                Age = 0f,
                MaxLifetime = Mathf.Max(0.35f, baseLife * jitter),
                InitialSpeed = speed,
                Thermalization = 0f,
                Radius = 0.062f,
                IsSecondary = true,
                IsAlive = true,
                LastMirrorId = -1
            };
        }

        private void RemoveParticleAt(int index)
        {
            int last = _activeCount - 1;
            if (index < last)
                _particles[index] = _particles[last];
            _activeCount = last;
        }
    }
}
