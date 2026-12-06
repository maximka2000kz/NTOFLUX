using System;
using UnityEngine;

namespace RadiationSim.Core
{
    public enum EmitterMode
    {
        Omnidirectional = 0,
        Conical = 1,
        Beam = 2
    }

    public enum PresetScenario
    {
        ConcreteAttenuation = 0,
        MirrorMagnetBox = 1,
        ModeratorGraphiteRod = 2,
        FreeSandbox = 3
    }

    public enum InteractableKind
    {
        OpaqueShield,
        AttenuationShield,
        ReflectiveMirror,
        ModeratorZone,
        Electromagnet,
        DosimeterSphere,
        SecondaryEmitter,
        ShieldedBox
    }

    public struct ParticleState
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 Origin;
        public float Charge;
        public float IntrinsicIntensity;
        public float EffectiveIntensity;
        public float Age;
        public float MaxLifetime;
        public float InitialSpeed;
        public float Thermalization;
        public float Radius;
        public bool IsSecondary;
        public bool IsAlive;
        public int LastMirrorId;
    }

    public readonly struct SegmentHit
    {
        public readonly float TEnter;
        public readonly float TExit;
        public readonly Vector3 Normal;

        public SegmentHit(float tEnter, float tExit, Vector3 normal)
        {
            TEnter = tEnter;
            TExit = tExit;
            Normal = normal;
        }
    }

    public class EmitterConfig
    {
        public Vector3 Position = new Vector3(0f, 0f, -4.0f);
        public float YawDeg = 0f;
        public float PitchDeg = 0f;
        public EmitterMode Mode = EmitterMode.Conical;
        public float EmissionRate = 280f;
        public float InitialSpeed = 10f;
        public float ConeHalfAngleDeg = 28f;
        public float BeamDivergenceDeg = 0.5f;
        public float BaseLifetime = 4.5f;
        public float LifetimeVariance = 0.25f;
        public float ParticleCharge = 1.0f;
        public float BaseIntensity = 1.0f;
        public float InverseSquareRefDist = 2.5f;

        public Vector3 MuzzleWorldPosition
        {
            get
            {
                Quaternion rot = Quaternion.Euler(PitchDeg, YawDeg, 0f);
                return Position + new Vector3(0f, 0.85f, 0f) + rot * new Vector3(0f, 0f, 0.56f);
            }
        }

        public Vector3 ForwardDirection => Quaternion.Euler(PitchDeg, YawDeg, 0f) * Vector3.forward;
    }

    public struct DosimeterGridConfig
    {
        public int CountX;
        public int CountZ;
        public float SphereScale;
        public float Spacing;
        public Vector3 CenterPosition;
    }

    public struct TelemetrySnapshot
    {
        public float Fps;
        public float SimStepMs;
        public float CpuLoadPercent;
        public float GpuFrameMs;
        public int ActiveParticles;
        public int SimulatedObjects;
    }

    public struct EditablePropertySnapshot
    {
        public int ObjectId;
        public string Name;
        public InteractableKind Kind;
        public bool IsEnabled;
        public Vector3 Position;
        public float YawDeg;
        public Vector3 Scale;

        public float Density;
        public float AttenuationCoeff;
        public float Reflectivity;
        public float MagnetStrength;
        public int MagnetPolarity;
        public float ModeratorGasDensity;
        public float AccumulatedDose;
        public float CriticalThreshold;
        public bool IsSecondaryActive;
    }

    /// <summary>
    /// Extensible physical interactable contract inside the pure math kernel.
    /// Adding a new obstacle/field behavior requires only implementing this interface.
    /// </summary>
    public interface IRadiationInteractable
    {
        int Id { get; }
        string DisplayName { get; }
        InteractableKind Kind { get; }
        bool IsEnabled { get; set; }

        void SyncTransform(Vector3 position, Quaternion rotation, Vector3 scale);
        bool TryGetSegmentHit(Vector3 p0, Vector3 p1, out SegmentHit hit);

        bool TryProcessSegment(
            ref ParticleState particle,
            Vector3 p0,
            Vector3 p1,
            in SegmentHit hit,
            float dt,
            out Vector3 nextPos,
            out Vector3 nextVel,
            out float remainingFraction);

        void ResetState();
    }

    public interface IMagneticFieldSource : IRadiationInteractable
    {
        void AccumulateMagneticField(Vector3 worldPos, ref Vector3 bField);
    }

    public interface ISecondaryEmissionSource : IRadiationInteractable
    {
        bool IsActivated { get; }
        bool ActivationNotified { get; set; }
        bool IsEmittingSecondary { get; }
        Vector3 SecondaryEmitOrigin { get; }
        float SecondaryEmissionRate { get; }
        float SecondarySpeed { get; }
        float SecondaryBaseLifetime { get; }
        float EmitAccumulator { get; set; }
    }

    /// <summary>
    /// Decoupled controller contract for UI and external modules.
    /// </summary>
    public interface ISimulationController
    {
        bool IsPaused { get; set; }
        float SimulationSpeed { get; set; }
        PresetScenario CurrentPreset { get; }
        EmitterConfig Emitter { get; }
        DosimeterGridConfig DosimeterGrid { get; }
        int SelectedObjectId { get; }

        event Action<TelemetrySnapshot> OnTelemetryUpdated;
        event Action<int> OnSelectionChanged;
        event Action<PresetScenario> OnPresetChanged;
        event Action<int, string> OnSecondaryEmitterActivated;

        void LoadPreset(PresetScenario preset);
        void ResetSimulation();
        void ApplyEmitterSettings();
        void RebuildDosimeterGrid(DosimeterGridConfig config);
        void SelectObject(int objectId);
        int SpawnObject(InteractableKind kind, Vector3 position);
        void DeleteSelectedObject();

        bool TryGetObjectSnapshot(int objectId, out EditablePropertySnapshot snapshot);
        void UpdateObjectProperties(EditablePropertySnapshot updated);
    }
}
