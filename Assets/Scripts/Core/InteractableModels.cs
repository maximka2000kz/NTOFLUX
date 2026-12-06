using System;
using UnityEngine;

namespace RadiationSim.Core
{
    public abstract class RadiationInteractableBase : IRadiationInteractable
    {
        public int Id { get; }
        public string DisplayName { get; }
        public abstract InteractableKind Kind { get; }
        public bool IsEnabled { get; set; } = true;

        protected Vector3 Position;
        protected Quaternion Rotation = Quaternion.identity;
        protected Quaternion InvRotation = Quaternion.identity;
        protected Vector3 Scale = Vector3.one;

        protected RadiationInteractableBase(int id, string name)
        {
            Id = id;
            DisplayName = name;
        }

        public virtual void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Position = position;
            Rotation = rotation;
            InvRotation = Quaternion.Inverse(rotation);
            Scale = new Vector3(
                Mathf.Max(0.05f, scale.x),
                Mathf.Max(0.05f, scale.y),
                Mathf.Max(0.05f, scale.z));
        }

        public virtual bool TryGetSegmentHit(Vector3 p0, Vector3 p1, out SegmentHit hit)
        {
            hit = default;
            return false;
        }

        public virtual bool TryProcessSegment(
            ref ParticleState particle,
            Vector3 p0,
            Vector3 p1,
            in SegmentHit hit,
            float dt,
            out Vector3 nextPos,
            out Vector3 nextVel,
            out float remainingFraction)
        {
            nextPos = p1;
            nextVel = particle.Velocity;
            remainingFraction = 0f;
            return false;
        }

        public virtual void ResetState() { }
    }

    public abstract class ObbInteractableBase : RadiationInteractableBase
    {
        private readonly Vector3 _localCenter;
        private readonly Vector3 _baseHalfExtents;

        protected Vector3 _worldCenter;
        protected Vector3 _worldHalfExtents;

        protected virtual bool NeedsHitNormal => false;

        protected ObbInteractableBase(int id, string name, Vector3 localCenter, Vector3 baseHalfExtents)
            : base(id, name)
        {
            _localCenter = localCenter;
            _baseHalfExtents = baseHalfExtents;
            _worldCenter = localCenter;
            _worldHalfExtents = baseHalfExtents;
        }

        public override void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            base.SyncTransform(position, rotation, scale);
            _worldCenter = Position + Rotation * Vector3.Scale(_localCenter, Scale);
            _worldHalfExtents = Vector3.Scale(_baseHalfExtents, Scale);
        }

        public override bool TryGetSegmentHit(Vector3 p0, Vector3 p1, out SegmentHit hit)
        {
            if (NeedsHitNormal)
            {
                if (MathHelpers.IntersectSegmentOBB(p0, p1, _worldCenter, InvRotation, Rotation, _worldHalfExtents, out float tEnter, out float tExit, out Vector3 normal))
                {
                    hit = new SegmentHit(tEnter, tExit, normal);
                    return true;
                }
            }
            else
            {
                if (MathHelpers.IntersectSegmentOBB(p0, p1, _worldCenter, InvRotation, _worldHalfExtents, out float tEnter, out float tExit))
                {
                    hit = new SegmentHit(tEnter, tExit, Vector3.zero);
                    return true;
                }
            }

            hit = default;
            return false;
        }
    }

    public sealed class OpaqueShieldModel : ObbInteractableBase
    {
        public override InteractableKind Kind => InteractableKind.OpaqueShield;

        public OpaqueShieldModel(int id, string name = "Свинцовый экран")
            : base(id, name, new Vector3(0f, 0.70f, 0f), new Vector3(1.02f, 0.72f, 0.24f)) { }

        public override bool TryProcessSegment(
            ref ParticleState particle, Vector3 p0, Vector3 p1, in SegmentHit hit, float dt,
            out Vector3 nextPos, out Vector3 nextVel, out float remainingFraction)
        {
            particle.IsAlive = false;
            particle.IntrinsicIntensity = 0f;
            nextPos = Vector3.Lerp(p0, p1, hit.TEnter);
            nextVel = Vector3.zero;
            remainingFraction = 0f;
            return true;
        }
    }

    public sealed class ShieldedBoxModel : RadiationInteractableBase
    {
        public override InteractableKind Kind => InteractableKind.ShieldedBox;

        private struct LocalBox { public Vector3 Center; public Vector3 HalfExtents; }

        // Matches Shielded_Box.fbx geometry in Unity local space (aperture open on +X face at Y=0.85)
        private static readonly LocalBox[] WallBoxes = new[]
        {
            new LocalBox { Center = new Vector3(0f, 0.06f, 0f), HalfExtents = new Vector3(1.08f, 0.06f, 1.04f) },
            new LocalBox { Center = new Vector3(0f, 1.40f, 0f), HalfExtents = new Vector3(1.08f, 0.05f, 1.04f) },
            new LocalBox { Center = new Vector3(0f, 0.75f, -0.93f), HalfExtents = new Vector3(1.05f, 0.65f, 0.08f) },
            new LocalBox { Center = new Vector3(0f, 0.75f, 0.93f), HalfExtents = new Vector3(1.05f, 0.65f, 0.08f) },
            new LocalBox { Center = new Vector3(-0.98f, 0.75f, 0f), HalfExtents = new Vector3(0.08f, 0.65f, 0.96f) },
            new LocalBox { Center = new Vector3(0.98f, 0.34f, 0f), HalfExtents = new Vector3(0.08f, 0.23f, 0.96f) },
            new LocalBox { Center = new Vector3(0.98f, 1.26f, 0f), HalfExtents = new Vector3(0.08f, 0.13f, 0.96f) },
            new LocalBox { Center = new Vector3(0.98f, 0.85f, -0.66f), HalfExtents = new Vector3(0.08f, 0.28f, 0.30f) },
            new LocalBox { Center = new Vector3(0.98f, 0.85f, 0.66f), HalfExtents = new Vector3(0.08f, 0.28f, 0.30f) }
        };

        private readonly Vector3[] _worldCenters = new Vector3[WallBoxes.Length];
        private readonly Vector3[] _worldHalfExtents = new Vector3[WallBoxes.Length];

        public ShieldedBoxModel(int id, string name = "Защитная коробка") : base(id, name)
        {
            for (int i = 0; i < WallBoxes.Length; i++)
            {
                _worldCenters[i] = WallBoxes[i].Center;
                _worldHalfExtents[i] = WallBoxes[i].HalfExtents;
            }
        }

        public override void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            base.SyncTransform(position, rotation, scale);
            for (int i = 0; i < WallBoxes.Length; i++)
            {
                _worldCenters[i] = Position + Rotation * Vector3.Scale(WallBoxes[i].Center, Scale);
                _worldHalfExtents[i] = Vector3.Scale(WallBoxes[i].HalfExtents, Scale);
            }
        }

        public override bool TryGetSegmentHit(Vector3 p0, Vector3 p1, out SegmentHit hit)
        {
            bool any = false;
            float earliest = 2f;
            float bestExit = 0f;

            for (int i = 0; i < WallBoxes.Length; i++)
            {
                if (MathHelpers.IntersectSegmentOBB(p0, p1, _worldCenters[i], InvRotation, _worldHalfExtents[i], out float tEnter, out float tExit))
                {
                    if (tEnter < earliest)
                    {
                        earliest = tEnter;
                        bestExit = tExit;
                        any = true;
                    }
                }
            }

            if (any)
            {
                hit = new SegmentHit(earliest, bestExit, Vector3.zero);
                return true;
            }

            hit = default;
            return false;
        }

        public override bool TryProcessSegment(
            ref ParticleState particle, Vector3 p0, Vector3 p1, in SegmentHit hit, float dt,
            out Vector3 nextPos, out Vector3 nextVel, out float remainingFraction)
        {
            particle.IsAlive = false;
            particle.IntrinsicIntensity = 0f;
            nextPos = Vector3.Lerp(p0, p1, hit.TEnter);
            nextVel = Vector3.zero;
            remainingFraction = 0f;
            return true;
        }
    }

    public sealed class AttenuationShieldModel : ObbInteractableBase
    {
        public override InteractableKind Kind => InteractableKind.AttenuationShield;
        public float Density = 2.4f;
        public float AttenuationMu = 1.05f;

        private readonly System.Random _rng;

        public AttenuationShieldModel(int id, string name = "Бетонный блок")
            : base(id, name, new Vector3(0f, 0.70f, 0f), new Vector3(0.90f, 0.66f, 0.50f))
        {
            _rng = new System.Random(1337 + id * 7919);
        }

        public override bool TryProcessSegment(
            ref ParticleState particle, Vector3 p0, Vector3 p1, in SegmentHit hit, float dt,
            out Vector3 nextPos, out Vector3 nextVel, out float remainingFraction)
        {
            nextPos = p1;
            nextVel = particle.Velocity;
            remainingFraction = 0f;

            float segLen = (p1 - p0).magnitude;
            float ds = Mathf.Max(0f, hit.TExit - hit.TEnter) * segLen;
            if (ds <= 1e-5f) return false;

            float factor = Mathf.Exp(-AttenuationMu * Density * ds);
            particle.IntrinsicIntensity *= factor;
            particle.EffectiveIntensity *= factor;
            particle.MaxLifetime = Mathf.Max(particle.Age + 0.05f, particle.MaxLifetime * Mathf.Lerp(0.88f, 1.0f, factor));

            float absorbProb = 1f - Mathf.Pow(factor, 0.55f);
            if (particle.IntrinsicIntensity < 0.025f || _rng.NextDouble() < absorbProb)
            {
                particle.IsAlive = false;
                nextPos = Vector3.Lerp(p0, p1, Mathf.Lerp(hit.TEnter, hit.TExit, 0.5f));
                nextVel = Vector3.zero;
                return true;
            }

            return false;
        }
    }

    public sealed class ReflectiveMirrorModel : ObbInteractableBase
    {
        public override InteractableKind Kind => InteractableKind.ReflectiveMirror;
        public float Reflectivity = 0.96f;

        private Vector3 _mirrorFront = Vector3.forward;

        protected override bool NeedsHitNormal => true;

        public ReflectiveMirrorModel(int id, string name = "Оптическое зеркало")
            : base(id, name, new Vector3(0f, 0.85f, 0.02f), new Vector3(0.72f, 0.46f, 0.06f)) { }

        public override void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            base.SyncTransform(position, rotation, scale);
            _mirrorFront = (Rotation * Vector3.forward).normalized;
        }

        public override bool TryProcessSegment(
            ref ParticleState particle, Vector3 p0, Vector3 p1, in SegmentHit hit, float dt,
            out Vector3 nextPos, out Vector3 nextVel, out float remainingFraction)
        {
            nextPos = p1;
            nextVel = particle.Velocity;
            remainingFraction = 0f;

            if (particle.LastMirrorId == Id)
                return false;

            if (Vector3.Dot(particle.Velocity.normalized, _mirrorFront) >= -0.05f && Vector3.Dot(hit.Normal, _mirrorFront) < 0.3f)
            {
                particle.IsAlive = false;
                nextPos = Vector3.Lerp(p0, p1, hit.TEnter);
                nextVel = Vector3.zero;
                return true;
            }

            Vector3 reflected = Vector3.Reflect(particle.Velocity, _mirrorFront);
            Vector3 hitPoint = Vector3.Lerp(p0, p1, hit.TEnter);

            particle.IntrinsicIntensity *= Reflectivity;
            particle.EffectiveIntensity *= Reflectivity;
            particle.LastMirrorId = Id;
            nextPos = hitPoint + _mirrorFront * 0.025f;
            nextVel = reflected;
            remainingFraction = Mathf.Clamp01(1f - hit.TEnter);
            return true;
        }
    }

    public sealed class ModeratorZoneModel : ObbInteractableBase
    {
        public override InteractableKind Kind => InteractableKind.ModeratorZone;
        public float DragCoefficient = 2.8f;
        public float GasDensity = 1.0f;
        public float MinSpeed = 2.0f;

        public ModeratorZoneModel(int id, string name = "Газовый замедлитель")
            : base(id, name, new Vector3(0f, 0.75f, 0f), new Vector3(1.02f, 0.65f, 0.75f)) { }

        public override bool TryProcessSegment(
            ref ParticleState particle, Vector3 p0, Vector3 p1, in SegmentHit hit, float dt,
            out Vector3 nextPos, out Vector3 nextVel, out float remainingFraction)
        {
            nextPos = p1;
            nextVel = particle.Velocity;
            remainingFraction = 0f;

            float insideFraction = Mathf.Clamp01(hit.TExit - hit.TEnter);
            if (insideFraction <= 1e-4f) return false;

            float dtInside = dt * insideFraction;
            float speed = particle.Velocity.magnitude;
            if (speed > MinSpeed)
            {
                float damp = Mathf.Exp(-DragCoefficient * GasDensity * dtInside);
                float newSpeed = Mathf.Max(MinSpeed, speed * damp);
                particle.Velocity = particle.Velocity * (newSpeed / speed);

                float refInit = Mathf.Max(particle.InitialSpeed, MinSpeed + 0.1f);
                particle.Thermalization = Mathf.Clamp01(1f - (newSpeed - MinSpeed) / (refInit - MinSpeed));
                particle.MaxLifetime += dtInside * 0.55f;
            }
            else
            {
                particle.Thermalization = 1f;
            }

            return false;
        }
    }

    public sealed class ElectromagnetModel : RadiationInteractableBase, IMagneticFieldSource
    {
        public override InteractableKind Kind => InteractableKind.Electromagnet;
        public float StrengthTesla = 2.0f;
        public int Polarity = 1;
        public float FieldRadius = 1.45f;

        private readonly Vector3 _localGapCenter = new Vector3(0.05f, 0.85f, 0f);
        private Vector3 _gapCenter = new Vector3(0.05f, 0.85f, 0f);
        private float _effRadius = 1.45f;
        private float _effRadiusSq = 1.45f * 1.45f;
        private Vector3 _fieldDir = Vector3.up;

        public ElectromagnetModel(int id, string name = "Электромагнит") : base(id, name) { }

        public override void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            base.SyncTransform(position, rotation, scale);
            _gapCenter = Position + Rotation * Vector3.Scale(_localGapCenter, Scale);
            float avgScale = (Scale.x + Scale.y + Scale.z) / 3f;
            _effRadius = FieldRadius * avgScale;
            _effRadiusSq = _effRadius * _effRadius;
            _fieldDir = (Rotation * Vector3.up).normalized;
        }

        public void AccumulateMagneticField(Vector3 worldPos, ref Vector3 bField)
        {
            if (!IsEnabled || Mathf.Abs(StrengthTesla) < 1e-4f || Polarity == 0)
                return;

            Vector3 delta = worldPos - _gapCenter;
            float distSq = delta.x * delta.x + delta.z * delta.z + (delta.y * 0.8f) * (delta.y * 0.8f);
            if (distSq >= _effRadiusSq) return;

            float normalized = Mathf.Sqrt(distSq) / _effRadius;
            float falloff = normalized < 0.58f ? 1.0f : Mathf.Pow(1f - (normalized - 0.58f) / 0.42f, 1.4f);
            bField += _fieldDir * (StrengthTesla * Polarity * falloff);
        }
    }

    public sealed class DosimeterSensorModel : RadiationInteractableBase
    {
        public override InteractableKind Kind => InteractableKind.DosimeterSphere;
        public float AccumulatedDose { get; private set; }
        public float ReferenceMaxDose = 22f;
        public float NormalizedDose => Mathf.Clamp01(AccumulatedDose / Mathf.Max(0.1f, ReferenceMaxDose));

        private readonly Vector3 _localSphereCenter = new Vector3(0f, 0.34f, 0f);
        private const float BaseRadius = 0.25f;

        private Vector3 _worldCenter = new Vector3(0f, 0.34f, 0f);
        private float _worldRadius = BaseRadius;

        public DosimeterSensorModel(int id, string name = "Сфера-дозиметр") : base(id, name) { }

        public override void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            base.SyncTransform(position, rotation, scale);
            _worldCenter = Position + Rotation * Vector3.Scale(_localSphereCenter, Scale);
            _worldRadius = BaseRadius * Mathf.Max(Scale.x, Mathf.Max(Scale.y, Scale.z));
        }

        public override bool TryGetSegmentHit(Vector3 p0, Vector3 p1, out SegmentHit hit)
        {
            if (MathHelpers.IntersectSegmentSphere(p0, p1, _worldCenter, _worldRadius, out float tEnter, out float tExit))
            {
                hit = new SegmentHit(tEnter, tExit, Vector3.zero);
                return true;
            }
            hit = default;
            return false;
        }

        public override bool TryProcessSegment(
            ref ParticleState particle, Vector3 p0, Vector3 p1, in SegmentHit hit, float dt,
            out Vector3 nextPos, out Vector3 nextVel, out float remainingFraction)
        {
            nextPos = p1;
            nextVel = particle.Velocity;
            remainingFraction = 0f;

            float residenceDt = dt * Mathf.Max(0f, hit.TExit - hit.TEnter);
            AccumulatedDose += particle.EffectiveIntensity * residenceDt * 60f;
            return false;
        }

        public override void ResetState()
        {
            AccumulatedDose = 0f;
        }
    }

    public sealed class SecondaryEmitterModel : ObbInteractableBase, ISecondaryEmissionSource
    {
        public override InteractableKind Kind => InteractableKind.SecondaryEmitter;
        public float AccumulatedDose { get; private set; }
        public float CriticalThreshold = 14f;
        public float ThermalBoost = 3.5f;
        public bool IsActivated { get; private set; }
        public bool ActivationNotified { get; set; }

        public float SecondaryEmissionRate { get; set; } = 200f;
        public float SecondarySpeed { get; set; } = 7.5f;
        public float SecondaryBaseLifetime { get; set; } = 3.2f;
        public float EmitAccumulator { get; set; }

        public bool IsEmittingSecondary => IsEnabled && IsActivated;
        public float NormalizedCharge => Mathf.Clamp01(AccumulatedDose / Mathf.Max(0.1f, CriticalThreshold));
        public Vector3 SecondaryEmitOrigin => _emitOrigin;

        private readonly Vector3 _localEmitOrigin = new Vector3(0f, 0.85f, 0f);
        private Vector3 _emitOrigin = new Vector3(0f, 0.85f, 0f);

        public SecondaryEmitterModel(int id, string name = "Графитовый стержень")
            : base(id, name, new Vector3(0f, 0.82f, 0f), new Vector3(0.24f, 0.62f, 0.24f)) { }

        public override void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            base.SyncTransform(position, rotation, scale);
            _emitOrigin = Position + Rotation * Vector3.Scale(_localEmitOrigin, Scale);
        }

        public override bool TryProcessSegment(
            ref ParticleState particle, Vector3 p0, Vector3 p1, in SegmentHit hit, float dt,
            out Vector3 nextPos, out Vector3 nextVel, out float remainingFraction)
        {
            nextPos = p1;
            nextVel = particle.Velocity;
            remainingFraction = 0f;

            if (particle.IsSecondary) return false;

            // Each particle is absorbed on first impact, so per-hit dose accumulation is already frame-rate independent.
            float weight = 1f + ThermalBoost * particle.Thermalization;
            AccumulatedDose += particle.EffectiveIntensity * weight;
            if (!IsActivated && AccumulatedDose >= CriticalThreshold)
            {
                IsActivated = true;
            }

            particle.IsAlive = false;
            nextPos = Vector3.Lerp(p0, p1, hit.TEnter);
            nextVel = Vector3.zero;
            return true;
        }

        public override void ResetState()
        {
            AccumulatedDose = 0f;
            IsActivated = false;
            ActivationNotified = false;
            EmitAccumulator = 0f;
        }
    }
}
