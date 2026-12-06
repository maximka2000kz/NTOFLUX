using System;
using System.Collections.Generic;
using RadiationSim.Core;
using UnityEngine;

namespace RadiationSim.Simulation
{
    public sealed class SimulationController : MonoBehaviour, ISimulationController
    {
        [Header("Core Prefabs & Materials")]
        [SerializeField] private Material particleInstancedMaterial;
        [SerializeField] private Material selectionOutlineMaterial;
        [SerializeField] private Transform emitterRigInstance;

        [Header("Interactable Prefabs")]
        [SerializeField] private GameObject leadShieldPrefab;
        [SerializeField] private GameObject concreteShieldPrefab;
        [SerializeField] private GameObject opticalMirrorPrefab;
        [SerializeField] private GameObject electromagnetPrefab;
        [SerializeField] private GameObject moderatorChamberPrefab;
        [SerializeField] private GameObject dosimeterSpherePrefab;
        [SerializeField] private GameObject graphiteRodPrefab;
        [SerializeField] private GameObject shieldedBoxPrefab;

        [Header("Initial Settings")]
        [SerializeField] private PresetScenario startupPreset = PresetScenario.ConcreteAttenuation;

        private readonly SimulationCore _core = new SimulationCore();
        private readonly Dictionary<int, SceneInteractableView> _views = new Dictionary<int, SceneInteractableView>();
        private readonly List<SceneInteractableView> _gridDosimeters = new List<SceneInteractableView>();
        private readonly List<int> _removalIdsBuffer = new List<int>(64);
        private readonly FrameTiming[] _frameTimings = new FrameTiming[1];

        private RadiationParticleRenderer _renderer;
        private Transform _objectsContainer;

        private float _simulationSpeed = 1.0f;
        private PresetScenario _currentPreset;
        private int _selectedId = -1;
        private DosimeterGridConfig _dosimeterGrid = new DosimeterGridConfig
        {
            CountX = 3,
            CountZ = 2,
            SphereScale = 1.55f,
            Spacing = 1.8f,
            CenterPosition = new Vector3(0f, 0f, 2.2f)
        };

        // Telemetry smoothing
        private float _telemetryTimer;
        private int _frameCounter;
        private float _fpsAccum;
        private float _lastFps = 60f;
        private float _lastCpuFrameMs = 16.6f;
        private float _lastGpuFrameMs = 4.0f;

        public bool IsPaused { get; set; }

        public float SimulationSpeed
        {
            get => _simulationSpeed;
            set => _simulationSpeed = Mathf.Clamp(value, 0.05f, 4.0f);
        }

        public PresetScenario CurrentPreset => _currentPreset;
        public EmitterConfig Emitter => _core.Emitter;
        public DosimeterGridConfig DosimeterGrid => _dosimeterGrid;
        public int SelectedObjectId => _selectedId;

        public event Action<TelemetrySnapshot> OnTelemetryUpdated;
        public event Action<int> OnSelectionChanged;
        public event Action<PresetScenario> OnPresetChanged;
        public event Action<int, string> OnSecondaryEmitterActivated;

        private void Awake()
        {
            Application.runInBackground = true;
            IsPaused = false;

            var containerGo = new GameObject("Объекты симуляции");
            _objectsContainer = containerGo.transform;
            _objectsContainer.SetParent(transform, false);

            if (particleInstancedMaterial != null)
                _renderer = new RadiationParticleRenderer(particleInstancedMaterial);

            _core.OnSecondaryEmitterActivated += HandleSecondaryActivated;
        }

        private void Start()
        {
            LoadPreset(startupPreset);
        }

        private void OnDestroy()
        {
            _core.OnSecondaryEmitterActivated -= HandleSecondaryActivated;
            _renderer?.Dispose();
        }

        private void Update()
        {
            // Sync transforms in case an object was moved or edited in Inspector
            foreach (var kv in _views)
            {
                var view = kv.Value;
                if (view == null) continue;
                view.SyncToCore();
            }

            if (!IsPaused)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.04f) * _simulationSpeed;
                // Substep cleanly at higher speeds to keep swept collisions rock-solid
                int substeps = dt > 0.022f ? 2 : 1;
                float subDt = dt / substeps;
                for (int s = 0; s < substeps; s++)
                    _core.Step(subDt);
            }

            foreach (var kv in _views)
            {
                var view = kv.Value;
                if (view == null) continue;
                view.RefreshVisualState(true);
            }

            _renderer?.Render(_core);

            UpdateTelemetry();
        }

        public void LoadPreset(PresetScenario preset)
        {
            IsPaused = false;
            _currentPreset = preset;
            ClearAllObjects();
            _core.ClearParticlesAndResetStates();
            ResetEmitterDefaults();

            switch (preset)
            {
                case PresetScenario.ConcreteAttenuation:
                    SetupConcreteAttenuationPreset();
                    break;
                case PresetScenario.MirrorMagnetBox:
                    SetupMirrorMagnetBoxPreset();
                    break;
                case PresetScenario.ModeratorGraphiteRod:
                    SetupModeratorGraphiteRodPreset();
                    break;
                default:
                    SetupFreeSandboxPreset();
                    break;
            }

            ApplyEmitterSettings();
            SelectObject(-1);
            OnPresetChanged?.Invoke(_currentPreset);
        }

        public void ResetSimulation()
        {
            _core.ClearParticlesAndResetStates();
            foreach (var kv in _views)
            {
                var view = kv.Value;
                if (view == null) continue;
                view.RefreshVisualState();
            }
        }

        public void ApplyEmitterSettings()
        {
            if (emitterRigInstance != null)
            {
                emitterRigInstance.position = _core.Emitter.Position;
                emitterRigInstance.rotation = Quaternion.Euler(_core.Emitter.PitchDeg, _core.Emitter.YawDeg, 0f);
            }
        }

        public void RebuildDosimeterGrid(DosimeterGridConfig config)
        {
            config.CountX = Mathf.Clamp(config.CountX, 1, 8);
            config.CountZ = Mathf.Clamp(config.CountZ, 1, 8);
            config.Spacing = Mathf.Clamp(config.Spacing, 0.55f, 3.5f);
            config.SphereScale = Mathf.Clamp(config.SphereScale, 0.5f, 2.5f);
            _dosimeterGrid = config;

            for (int i = _gridDosimeters.Count - 1; i >= 0; i--)
            {
                var view = _gridDosimeters[i];
                if (view != null)
                    RemoveObjectInternal(view.ObjectId);
            }
            _gridDosimeters.Clear();

            float halfX = (config.CountX - 1) * config.Spacing * 0.5f;
            float halfZ = (config.CountZ - 1) * config.Spacing * 0.5f;

            for (int ix = 0; ix < config.CountX; ix++)
            {
                for (int iz = 0; iz < config.CountZ; iz++)
                {
                    Vector3 pos = config.CenterPosition + new Vector3(ix * config.Spacing - halfX, 0f, iz * config.Spacing - halfZ);
                    int id = SpawnInternal(InteractableKind.DosimeterSphere, $"Сфера-дозиметр ({ix + 1}-{iz + 1})", pos, 0f, Vector3.one * config.SphereScale);
                    if (_views.TryGetValue(id, out var view) && view != null)
                        _gridDosimeters.Add(view);
                }
            }
        }

        public void SelectObject(int objectId)
        {
            if (_selectedId == objectId) return;

            if (_selectedId > 0 && _views.TryGetValue(_selectedId, out var prevView) && prevView != null)
                prevView.SetSelected(false);

            _selectedId = objectId;

            if (_selectedId > 0 && _views.TryGetValue(_selectedId, out var newView) && newView != null)
                newView.SetSelected(true);

            OnSelectionChanged?.Invoke(_selectedId);
        }

        public int SpawnObject(InteractableKind kind, Vector3 position)
        {
            Vector3 defaultScale = kind == InteractableKind.DosimeterSphere ? Vector3.one * 1.5f : Vector3.one;
            int id = SpawnInternal(kind, null, position, 0f, defaultScale);
            if (id > 0)
                SelectObject(id);
            return id;
        }

        public void DeleteSelectedObject()
        {
            if (_selectedId <= 0 || !_views.ContainsKey(_selectedId)) return;
            RemoveObjectInternal(_selectedId);
        }

        public bool TryGetObjectSnapshot(int objectId, out EditablePropertySnapshot snapshot)
        {
            if (_views.TryGetValue(objectId, out var view) && view != null && view.Model != null)
            {
                snapshot = BuildSnapshot(view);
                return true;
            }
            snapshot = default;
            return false;
        }

        public void UpdateObjectProperties(EditablePropertySnapshot updated)
        {
            if (!_views.TryGetValue(updated.ObjectId, out var view) || view == null || view.Model == null) return;

            view.transform.position = updated.Position;
            view.transform.rotation = Quaternion.Euler(0f, updated.YawDeg, 0f);
            view.transform.localScale = new Vector3(
                Mathf.Max(0.15f, updated.Scale.x),
                Mathf.Max(0.15f, updated.Scale.y),
                Mathf.Max(0.15f, updated.Scale.z));

            var m = view.Model;
            m.IsEnabled = updated.IsEnabled;

            switch (m)
            {
                case AttenuationShieldModel conc:
                    conc.Density = Mathf.Clamp(updated.Density, 0.1f, 15f);
                    conc.AttenuationMu = Mathf.Clamp(updated.AttenuationCoeff, 0.05f, 6f);
                    break;
                case ReflectiveMirrorModel mir:
                    mir.Reflectivity = Mathf.Clamp(updated.Reflectivity, 0.1f, 1f);
                    break;
                case ElectromagnetModel mag:
                    mag.StrengthTesla = Mathf.Clamp(updated.MagnetStrength, 0f, 6f);
                    mag.Polarity = updated.MagnetPolarity == 0 ? 0 : (updated.MagnetPolarity > 0 ? 1 : -1);
                    break;
                case ModeratorZoneModel mod:
                    mod.GasDensity = Mathf.Clamp(updated.ModeratorGasDensity, 0.05f, 4f);
                    break;
                case SecondaryEmitterModel rod:
                    rod.CriticalThreshold = Mathf.Clamp(updated.CriticalThreshold, 1f, 100f);
                    break;
            }

            view.SyncToCore();
            view.RefreshVisualState();
        }

        private EditablePropertySnapshot BuildSnapshot(SceneInteractableView view)
        {
            var m = view.Model;
            var s = new EditablePropertySnapshot
            {
                ObjectId = m.Id,
                Name = m.DisplayName,
                Kind = m.Kind,
                IsEnabled = m.IsEnabled,
                Position = view.transform.position,
                YawDeg = view.transform.eulerAngles.y,
                Scale = view.transform.localScale
            };

            switch (m)
            {
                case AttenuationShieldModel conc:
                    s.Density = conc.Density;
                    s.AttenuationCoeff = conc.AttenuationMu;
                    break;
                case ReflectiveMirrorModel mir:
                    s.Reflectivity = mir.Reflectivity;
                    break;
                case ElectromagnetModel mag:
                    s.MagnetStrength = mag.StrengthTesla;
                    s.MagnetPolarity = mag.Polarity;
                    break;
                case ModeratorZoneModel mod:
                    s.ModeratorGasDensity = mod.GasDensity;
                    break;
                case DosimeterSensorModel dos:
                    s.AccumulatedDose = dos.AccumulatedDose;
                    break;
                case SecondaryEmitterModel rod:
                    s.AccumulatedDose = rod.AccumulatedDose;
                    s.CriticalThreshold = rod.CriticalThreshold;
                    s.IsSecondaryActive = rod.IsActivated;
                    break;
            }

            return s;
        }

        // =========================================================================
        // Mandatory Preset Scenarios
        // =========================================================================

        private void ResetEmitterDefaults()
        {
            var e = _core.Emitter;
            e.Position = new Vector3(0f, 0f, -4.0f);
            e.YawDeg = 0f;
            e.PitchDeg = 0f;
            e.Mode = EmitterMode.Conical;
            e.EmissionRate = 280f;
            e.InitialSpeed = 10f;
            e.ConeHalfAngleDeg = 28f;
            e.BeamDivergenceDeg = 0.5f;
            e.BaseLifetime = 4.5f;
            e.LifetimeVariance = 0.25f;
            e.ParticleCharge = 1.0f;
            e.BaseIntensity = 1.0f;
            e.InverseSquareRefDist = 2.5f;
        }

        private void SetupConcreteAttenuationPreset()
        {
            var e = _core.Emitter;
            e.Position = new Vector3(0f, 0f, -4.4f);
            e.YawDeg = 0f;
            e.PitchDeg = 0f;
            e.Mode = EmitterMode.Conical;
            e.ConeHalfAngleDeg = 40f;
            e.EmissionRate = 580f;
            e.InitialSpeed = 11.5f;
            e.BaseLifetime = 4.2f;
            e.LifetimeVariance = 0.25f;
            e.ParticleCharge = 1.0f;
            e.BaseIntensity = 1.0f;
            e.InverseSquareRefDist = 3.5f;

            static void ConfigureConcrete(AttenuationShieldModel m)
            {
                m.Density = 2.0f;
                m.AttenuationMu = 0.85f;
            }

            // 3 concrete slabs arranged symmetrically inside the 40-deg cone (0.22m, 0.72m, 1.55m)
            SpawnInternal<AttenuationShieldModel>(InteractableKind.AttenuationShield, "Бетон тонкий (0.22 м)", new Vector3(-2.15f, 0f, -0.70f), -34f, new Vector3(1.22f, 1.0f, 0.22f), ConfigureConcrete);
            SpawnInternal<AttenuationShieldModel>(InteractableKind.AttenuationShield, "Бетон средний (0.72 м)", new Vector3(0.0f, 0f, -0.35f), 0f, new Vector3(1.22f, 1.0f, 0.72f), ConfigureConcrete);
            SpawnInternal<AttenuationShieldModel>(InteractableKind.AttenuationShield, "Бетон толстый (1.55 м)", new Vector3(2.15f, 0f, -0.70f), 34f, new Vector3(1.22f, 1.0f, 1.55f), ConfigureConcrete);

            // Dosimeters aligned strictly along the radial ray behind each slab
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр (тонкий 1)", new Vector3(-2.95f, 0f, 0.45f), 0f, Vector3.one * 1.6f);
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр (тонкий 2)", new Vector3(-3.65f, 0f, 1.50f), 0f, Vector3.one * 1.6f);
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр (средний 1)", new Vector3(0.0f, 0f, 1.35f), 0f, Vector3.one * 1.6f);
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр (средний 2)", new Vector3(0.0f, 0f, 2.65f), 0f, Vector3.one * 1.6f);
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр (толстый 1)", new Vector3(2.95f, 0f, 0.45f), 0f, Vector3.one * 1.6f);
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр (толстый 2)", new Vector3(3.65f, 0f, 1.50f), 0f, Vector3.one * 1.6f);
        }

        private void SetupMirrorMagnetBoxPreset()
        {
            var e = _core.Emitter;
            e.Position = new Vector3(-5.3f, 0f, -3.4f);
            e.YawDeg = 0f;
            e.PitchDeg = 0f;
            e.Mode = EmitterMode.Beam;
            e.BeamDivergenceDeg = 0.35f;
            e.EmissionRate = 320f;
            e.InitialSpeed = 10.0f;
            e.BaseLifetime = 5.6f;
            e.LifetimeVariance = 0.20f;
            e.ParticleCharge = 1.0f;
            e.BaseIntensity = 1.0f;
            e.InverseSquareRefDist = 4.5f;

            // Angled mirror reflects +Z beam into +X along Z = +2.3
            SpawnInternal<ReflectiveMirrorModel>(InteractableKind.ReflectiveMirror, "Оптическое зеркало 45°", new Vector3(-5.3f, 0f, 2.3f), 135f, Vector3.one, mir =>
            {
                mir.Reflectivity = 0.98f;
            });

            // Magnet 1: ONLY active magnet initially, Yaw=+90 puts spine in back (+Z) and opens gap to camera
            SpawnInternal<ElectromagnetModel>(InteractableKind.Electromagnet, "Электромагнит 1 (активный)", new Vector3(-0.9f, 0f, 2.3f), 90f, Vector3.one, mag =>
            {
                mag.StrengthTesla = 1.60f;
                mag.Polarity = -1;
                mag.IsEnabled = true;
            });

            static void ConfigureStandbyMagnet(ElectromagnetModel mag)
            {
                mag.StrengthTesla = 0f;
                mag.Polarity = 1;
                mag.IsEnabled = false;
            }

            // Magnet 2 & Magnet 3: present on bench, zero influence initially
            SpawnInternal<ElectromagnetModel>(InteractableKind.Electromagnet, "Электромагнит 2 (резерв)", new Vector3(-2.4f, 0f, -2.1f), 0f, Vector3.one, ConfigureStandbyMagnet);
            SpawnInternal<ElectromagnetModel>(InteractableKind.Electromagnet, "Электромагнит 3 (резерв)", new Vector3(3.6f, 0f, 3.2f), 90f, Vector3.one, ConfigureStandbyMagnet);

            // Closed Shielded Box positioned so Yaw=+200 aims +X aperture directly at incoming curved beam from Magnet_1
            SpawnInternal(InteractableKind.ShieldedBox, "Защитная коробка", new Vector3(3.4f, 0f, 0.72f), 200f, Vector3.one);

            // Dosimeter inside the closed box (sits on internal pad at Y=0.16)
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр внутри коробки", new Vector3(3.45f, 0.16f, 0.70f), 0f, Vector3.one * 1.55f);

            // Control dosimeter behind solid rear wall of the box (stays cool blue)
            SpawnInternal(InteractableKind.DosimeterSphere, "Дозиметр внешний (контроль)", new Vector3(5.6f, 0f, 0.15f), 0f, Vector3.one * 1.5f);
        }

        private void SetupModeratorGraphiteRodPreset()
        {
            var e = _core.Emitter;
            e.Position = new Vector3(-5.5f, 0f, 0f);
            e.YawDeg = 90f;
            e.PitchDeg = 0f;
            e.Mode = EmitterMode.Conical;
            e.ConeHalfAngleDeg = 7f;
            e.EmissionRate = 300f;
            e.InitialSpeed = 12.5f;
            e.BaseLifetime = 5.8f;
            e.LifetimeVariance = 0.22f;
            e.ParticleCharge = 1.0f;
            e.BaseIntensity = 1.0f;
            e.InverseSquareRefDist = 3.5f;

            // Gas moderator slows down beam from 12.5 m/s to ~2.1 m/s
            SpawnInternal<ModeratorZoneModel>(InteractableKind.ModeratorZone, "Газовый замедлитель", new Vector3(-1.5f, 0f, 0f), 0f, Vector3.one, mod =>
            {
                mod.DragCoefficient = 3.1f;
                mod.GasDensity = 1.15f;
                mod.MinSpeed = 2.1f;
            });

            // Graphite rod absorbs thermalized stream -> becomes secondary omnidirectional emitter
            SpawnInternal<SecondaryEmitterModel>(InteractableKind.SecondaryEmitter, "Графитовый стержень", new Vector3(1.8f, 0f, 0f), 0f, Vector3.one, rod =>
            {
                rod.CriticalThreshold = 28f;
                rod.ThermalBoost = 4.0f;
                rod.SecondaryEmissionRate = 240f;
                rod.SecondarySpeed = 6.5f;
                rod.SecondaryBaseLifetime = 3.5f;
            });

            // Ring of dosimeters around the Graphite Rod to register secondary omnidirectional burst
            int ringCount = 8;
            float ringRadius = 2.45f;
            for (int i = 0; i < ringCount; i++)
            {
                float angle = i * (Mathf.PI * 2f / ringCount);
                if (Mathf.Abs(Mathf.Cos(angle) + 1f) < 0.25f) continue;
                Vector3 pos = new Vector3(1.8f + Mathf.Cos(angle) * ringRadius, 0f, Mathf.Sin(angle) * ringRadius);
                SpawnInternal(InteractableKind.DosimeterSphere, $"Дозиметр кольца {i + 1}", pos, 0f, Vector3.one * 1.55f);
            }
        }

        private void SetupFreeSandboxPreset()
        {
            var e = _core.Emitter;
            e.Position = new Vector3(0f, 0f, 0f);
            e.YawDeg = 0f;
            e.PitchDeg = 0f;
            e.Mode = EmitterMode.Omnidirectional;
            e.EmissionRate = 360f;
            e.InitialSpeed = 9.5f;
            e.BaseLifetime = 4.0f;
            e.LifetimeVariance = 0.25f;
            e.ParticleCharge = 1.0f;
            e.InverseSquareRefDist = 2.5f;

            SpawnInternal(InteractableKind.OpaqueShield, "Свинцовый экран 1", new Vector3(-3.0f, 0f, 2.2f), -35f, Vector3.one);
            SpawnInternal(InteractableKind.ReflectiveMirror, "Оптическое зеркало 1", new Vector3(3.0f, 0f, 2.2f), -135f, Vector3.one);
            SpawnInternal(InteractableKind.Electromagnet, "Электромагнит 1", new Vector3(0f, 0f, -3.2f), 0f, Vector3.one);
            RebuildDosimeterGrid(new DosimeterGridConfig
            {
                CountX = 3,
                CountZ = 2,
                SphereScale = 1.45f,
                Spacing = 2.2f,
                CenterPosition = new Vector3(0f, 0f, 3.0f)
            });
        }

        // =========================================================================
        // Object Factory & Telemetry
        // =========================================================================

        private int SpawnInternal(InteractableKind kind, string displayName, Vector3 pos, float yawDeg, Vector3 scale)
            => SpawnInternal<IRadiationInteractable>(kind, displayName, pos, yawDeg, scale, null);

        private int SpawnInternal<TModel>(
            InteractableKind kind,
            string displayName,
            Vector3 pos,
            float yawDeg,
            Vector3 scale,
            Action<TModel> configure = null) where TModel : class, IRadiationInteractable
        {
            GameObject prefab = GetPrefabForKind(kind);
            if (prefab == null)
            {
                Debug.LogError($"Missing prefab for {kind}");
                return -1;
            }

            int id = _core.AllocateId();
            string finalName = string.IsNullOrEmpty(displayName) ? $"{GetKindRussianName(kind)} {id}" : displayName;
            IRadiationInteractable model = CreateCoreModel(kind, id, finalName);
            if (configure != null && model is TModel typedModel)
                configure(typedModel);

            _core.RegisterInteractable(model);

            GameObject go = Instantiate(prefab, pos, Quaternion.Euler(0f, yawDeg, 0f), _objectsContainer);
            go.name = finalName;
            go.transform.localScale = scale;

            var view = go.GetComponent<SceneInteractableView>() ?? go.AddComponent<SceneInteractableView>();
            view.Bind(model, selectionOutlineMaterial);
            _views[id] = view;
            return id;
        }

        private void RemoveObjectInternal(int id)
        {
            if (_views.TryGetValue(id, out var view))
            {
                _views.Remove(id);
                if (view != null)
                {
                    _gridDosimeters.Remove(view);
                    view.gameObject.SetActive(false);
                    Destroy(view.gameObject);
                }
            }

            _core.UnregisterInteractable(id);
            if (_selectedId == id)
                SelectObject(-1);
        }

        private GameObject GetPrefabForKind(InteractableKind kind)
        {
            return kind switch
            {
                InteractableKind.OpaqueShield => leadShieldPrefab,
                InteractableKind.AttenuationShield => concreteShieldPrefab,
                InteractableKind.ReflectiveMirror => opticalMirrorPrefab,
                InteractableKind.Electromagnet => electromagnetPrefab,
                InteractableKind.ModeratorZone => moderatorChamberPrefab,
                InteractableKind.DosimeterSphere => dosimeterSpherePrefab,
                InteractableKind.SecondaryEmitter => graphiteRodPrefab,
                InteractableKind.ShieldedBox => shieldedBoxPrefab,
                _ => null
            };
        }

        private static string GetKindRussianName(InteractableKind kind)
        {
            return kind switch
            {
                InteractableKind.OpaqueShield => "Свинцовый экран",
                InteractableKind.AttenuationShield => "Бетонный блок",
                InteractableKind.ReflectiveMirror => "Оптическое зеркало",
                InteractableKind.ModeratorZone => "Газовый замедлитель",
                InteractableKind.Electromagnet => "Электромагнит",
                InteractableKind.DosimeterSphere => "Сфера-дозиметр",
                InteractableKind.SecondaryEmitter => "Графитовый стержень",
                InteractableKind.ShieldedBox => "Защитная коробка",
                _ => kind.ToString()
            };
        }

        private static IRadiationInteractable CreateCoreModel(InteractableKind kind, int id, string name)
        {
            return kind switch
            {
                InteractableKind.OpaqueShield => new OpaqueShieldModel(id, name),
                InteractableKind.AttenuationShield => new AttenuationShieldModel(id, name),
                InteractableKind.ReflectiveMirror => new ReflectiveMirrorModel(id, name),
                InteractableKind.ModeratorZone => new ModeratorZoneModel(id, name),
                InteractableKind.Electromagnet => new ElectromagnetModel(id, name),
                InteractableKind.DosimeterSphere => new DosimeterSensorModel(id, name),
                InteractableKind.SecondaryEmitter => new SecondaryEmitterModel(id, name),
                InteractableKind.ShieldedBox => new ShieldedBoxModel(id, name),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
            };
        }

        private void ClearAllObjects()
        {
            _removalIdsBuffer.Clear();
            foreach (var kv in _views)
                _removalIdsBuffer.Add(kv.Key);

            for (int i = 0; i < _removalIdsBuffer.Count; i++)
                RemoveObjectInternal(_removalIdsBuffer[i]);

            _views.Clear();
            _gridDosimeters.Clear();
            _core.ClearAllInteractables();
        }

        private void HandleSecondaryActivated(ISecondaryEmissionSource rod)
        {
            OnSecondaryEmitterActivated?.Invoke(rod.Id, rod.DisplayName);
        }

        private void UpdateTelemetry()
        {
            FrameTimingManager.CaptureFrameTimings();
            float dt = Time.unscaledDeltaTime;
            _frameCounter++;
            _fpsAccum += dt;
            _telemetryTimer += dt;

            if (_telemetryTimer < 0.20f) return;

            _lastFps = _frameCounter / Mathf.Max(0.001f, _fpsAccum);
            _frameCounter = 0;
            _fpsAccum = 0f;
            _telemetryTimer = 0f;

            uint count = FrameTimingManager.GetLatestTimings(1, _frameTimings);
            float avgFrameMs = 1000f / Mathf.Max(1f, _lastFps);

            _lastCpuFrameMs = (count > 0 && _frameTimings[0].cpuFrameTime > 0.01f)
                ? (float)_frameTimings[0].cpuFrameTime
                : avgFrameMs;

            _lastGpuFrameMs = (count > 0 && _frameTimings[0].gpuFrameTime > 0.01f)
                ? (float)_frameTimings[0].gpuFrameTime
                : Mathf.Max(0.4f, _lastCpuFrameMs * 0.42f);

            const float budgetMs = 16.667f; // 60 FPS frame budget
            float cpuLoadPct = Mathf.Clamp((Mathf.Max(_core.LastStepMs, _lastCpuFrameMs) / budgetMs) * 100f, 0.5f, 100f);

            OnTelemetryUpdated?.Invoke(new TelemetrySnapshot
            {
                Fps = _lastFps,
                SimStepMs = _core.LastStepMs,
                CpuLoadPercent = cpuLoadPct,
                GpuFrameMs = _lastGpuFrameMs,
                ActiveParticles = _core.ActiveParticleCount,
                SimulatedObjects = _core.ObjectCount
            });
        }
    }
}
