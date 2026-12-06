using RadiationSim.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace RadiationSim.UI
{
    /// <summary>
    /// Completely isolated UI debug and control module.
    /// Communicates exclusively through ISimulationController and its events.
    /// Disabling this GameObject leaves the simulation core 100% operational.
    /// </summary>
    public sealed class SimulationDebugUI : MonoBehaviour
    {
        private delegate void SnapshotMutator(ref EditablePropertySnapshot s);

        [SerializeField] private MonoBehaviour controllerSource;

        private ISimulationController _controller;
        private UguiFactory _ui;

        private GameObject _canvasRoot, _leftPanel, _rightPanel;

        // Top HUD
        private Text _telemetryText, _pauseBtnText, _alertBannerText;
        private Dropdown _presetDropdown;
        private LabeledSlider _speedSlider;
        private float _alertTimer;

        // Emitter & Dosimeter Grid
        private readonly Button[] _modeButtons = new Button[3];
        private LabeledSlider _emRate, _emSpeed, _emCone, _emLife, _emVar, _emCharge, _emYaw, _emPitch;
        private LabeledSlider _gridX, _gridZ, _gridScale, _gridSpace;

        // Inspector
        private Text _selTitleText, _selNoneText, _magPolarityText, _dosDoseText, _rodStatusText;
        private Toggle _selEnabledToggle;
        private LabeledSlider _selYaw, _selScale, _selThick, _concDensity, _concMu, _mirRefl, _magStrength, _modGas, _rodThresh;
        private GameObject _selControlsGroup, _thickRow, _concreteGroup, _mirrorGroup, _magnetGroup, _moderatorGroup, _dosimeterGroup, _graphiteGroup;

        // Cached live-dose state to avoid redundant string allocations / canvas rebuilds
        private int _lastDoseObjectId = -1;
        private float _lastDoseValue = float.NaN;
        private float _lastDoseThreshold = float.NaN;
        private bool _lastSecondaryActive;

        private void OnEnable()
        {
            ResolveController();
            if (_canvasRoot == null)
            {
                _ui ??= new UguiFactory();
                BuildUI();
            }
            _canvasRoot.SetActive(true);
            EnsureEventSystem();

            if (_controller != null)
            {
                _controller.OnTelemetryUpdated += HandleTelemetry;
                _controller.OnSelectionChanged += HandleSelectionChanged;
                _controller.OnPresetChanged += HandlePresetChanged;
                _controller.OnSecondaryEmitterActivated += HandleSecondaryActivated;
                SyncAllControlsFromController();
            }
        }

        private void OnDisable()
        {
            if (_controller != null)
            {
                _controller.OnTelemetryUpdated -= HandleTelemetry;
                _controller.OnSelectionChanged -= HandleSelectionChanged;
                _controller.OnPresetChanged -= HandlePresetChanged;
                _controller.OnSecondaryEmitterActivated -= HandleSecondaryActivated;
            }
            if (_canvasRoot != null) _canvasRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            _ui?.Dispose();
            _ui = null;
        }

        private void Update()
        {
            if (_alertTimer > 0f && _alertBannerText != null)
            {
                _alertTimer -= Time.unscaledDeltaTime;
                if (_alertTimer <= 0f) _alertBannerText.gameObject.SetActive(false);
            }

            if (_controller != null && _controller.SelectedObjectId > 0 && _rightPanel != null && _rightPanel.activeSelf
                && _controller.TryGetObjectSnapshot(_controller.SelectedObjectId, out var snap))
            {
                float yawNorm = NormalizeYaw(snap.YawDeg);
                if (_selYaw.Slider != null && Mathf.Abs(_selYaw.Slider.value - yawNorm) > 0.05f)
                    _selYaw.Set(yawNorm);
            }
        }

        private void ResolveController()
        {
            if (_controller != null) return;
            _controller = controllerSource as ISimulationController;
            if (_controller != null) return;

            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
            {
                if (mb is ISimulationController sc) { _controller = sc; break; }
            }
        }

        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            var es = new GameObject("Система событий");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
        }

        private void BuildUI()
        {
            _canvasRoot = new GameObject("Канвас_HUD");
            _canvasRoot.transform.SetParent(transform, false);

            var canvas = _canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;

            var scaler = _canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.7f;
            _canvasRoot.AddComponent<GraphicRaycaster>();

            GameObject topBar = BuildTopBar();
            BuildLeftPanel();
            BuildRightPanel();
            BuildBottomHintAndAlert();

            // Keep TopBar last sibling so PresetDropdown list draws over Left/Right panels
            topBar.transform.SetAsLastSibling();
        }

        private GameObject BuildTopBar()
        {
            var topBar = _ui.CreatePanel("Верхняя_панель", _canvasRoot.transform, UguiFactory.BgHeader,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(0f, 54f), raycast: true);

            var hlg = topBar.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(12, 12, 8, 8);
            hlg.spacing = 10f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            _telemetryText = _ui.CreateText("Телеметрия", topBar.transform,
                "FPS: 60 | CPU: 0.00 мс (1%) | GPU: 0.00 мс | Частицы: 0 | Объекты: 0", 14, UguiFactory.TextMain, TextAnchor.MiddleLeft);
            UguiFactory.WithLayout(_telemetryText.gameObject, h: 36f, minW: 420f, flexW: 1f);

            _presetDropdown = _ui.CreateDropdown("Выбор_пресета", topBar.transform, new[]
            {
                "1. Бетон (экспон. затухание)",
                "2. Зеркало + Магнит + Коробка",
                "3. Замедлитель + Графит",
                "4. Свободная песочница"
            });
            UguiFactory.WithLayout(_presetDropdown.gameObject, w: 265f, h: 34f);
            _presetDropdown.onValueChanged.AddListener(idx => _controller?.LoadPreset((PresetScenario)idx));

            var pauseBtn = _ui.CreateButton("Кнопка_паузы", topBar.transform, "Пауза", new Color(0.16f, 0.42f, 0.62f, 1f), out _pauseBtnText);
            UguiFactory.WithLayout(pauseBtn.gameObject, w: 108f, h: 34f);
            pauseBtn.onClick.AddListener(() => { if (_controller == null) return; _controller.IsPaused = !_controller.IsPaused; UpdatePauseButtonLabel(); });

            var resetBtn = _ui.CreateButton("Кнопка_сброса", topBar.transform, "Сброс", new Color(0.55f, 0.24f, 0.18f, 1f), out _);
            UguiFactory.WithLayout(resetBtn.gameObject, w: 90f, h: 34f);
            resetBtn.onClick.AddListener(() => _controller?.ResetSimulation());

            var spdLbl = _ui.CreateText("Подпись_скорости", topBar.transform, "Скорость:", 13, UguiFactory.TextMuted, TextAnchor.MiddleRight);
            UguiFactory.WithLayout(spdLbl.gameObject, w: 68f, h: 34f);

            var spdSlider = _ui.CreateBareSlider("Слайдер_скорости", topBar.transform, 0.1f, 3.0f, 1.0f);
            UguiFactory.WithLayout(spdSlider.gameObject, w: 115f, h: 26f);

            var spdVal = _ui.CreateText("Значение_скорости", topBar.transform, "1.0x", 13, UguiFactory.AccentCyan, TextAnchor.MiddleLeft);
            UguiFactory.WithLayout(spdVal.gameObject, w: 42f, h: 34f);
            _speedSlider = new LabeledSlider(spdSlider, spdVal, "0.0'x'");
            spdSlider.onValueChanged.AddListener(v => { if (_controller != null) _controller.SimulationSpeed = v; spdVal.text = $"{v:F1}x"; });

            var togLeft = _ui.CreateButton("Кнопка_панели_излучателя", topBar.transform, "Излучатель", UguiFactory.BgCard, out _);
            UguiFactory.WithLayout(togLeft.gameObject, w: 116f, h: 34f);
            togLeft.onClick.AddListener(() => { if (_leftPanel != null) _leftPanel.SetActive(!_leftPanel.activeSelf); });

            var togRight = _ui.CreateButton("Кнопка_панели_инспектора", topBar.transform, "Инспектор", UguiFactory.BgCard, out _);
            UguiFactory.WithLayout(togRight.gameObject, w: 116f, h: 34f);
            togRight.onClick.AddListener(() => { if (_rightPanel != null) _rightPanel.SetActive(!_rightPanel.activeSelf); });

            return topBar;
        }

        private void BuildLeftPanel()
        {
            var content = _ui.MakeScrollablePanel("Левая_панель_излучателя", _canvasRoot.transform,
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(10f, 44f), new Vector2(332f, -62f), out _leftPanel);

            _ui.CreateSectionTitle(content, "ИЗЛУЧАТЕЛЬ РАДИАЦИИ");

            var modeRow = _ui.CreateHorizontalRow("Строка_режимов", content, 28f, 6f);
            string[] modeNames = { "Сфера", "Конус", "Луч" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var btn = _ui.CreateButton($"Режим_{modeNames[i]}", modeRow.transform, modeNames[i], UguiFactory.BgCard, out _);
                _modeButtons[i] = btn;
                btn.onClick.AddListener(() =>
                {
                    if (_controller == null) return;
                    _controller.Emitter.Mode = (EmitterMode)idx;
                    _controller.ApplyEmitterSettings();
                    HighlightModeButton(idx);
                    if (_emCone.Slider != null) _emCone.Slider.interactable = (idx == (int)EmitterMode.Conical);
                });
            }

            _emRate = _ui.CreateLabeledSlider(content, "Поток (ч/с)", 20f, 700f, 300f, "F0", v => { if (_controller != null) _controller.Emitter.EmissionRate = v; });
            _emSpeed = _ui.CreateLabeledSlider(content, "Скорость (м/с)", 2f, 22f, 10f, "F1", v => { if (_controller != null) _controller.Emitter.InitialSpeed = v; });
            _emCone = _ui.CreateLabeledSlider(content, "Угол конуса (°)", 3f, 60f, 28f, "F0", v => { if (_controller != null) _controller.Emitter.ConeHalfAngleDeg = v; });
            _emLife = _ui.CreateLabeledSlider(content, "Время жизни (с)", 1.0f, 10f, 4.5f, "F1", v => { if (_controller != null) _controller.Emitter.BaseLifetime = v; });
            _emVar = _ui.CreateLabeledSlider(content, "Разброс жизни", 0f, 0.55f, 0.25f, "F2", v => { if (_controller != null) _controller.Emitter.LifetimeVariance = v; });
            _emCharge = _ui.CreateLabeledSlider(content, "Заряд частицы (q)", -2f, 2f, 1f, "F1", v => { if (_controller != null) _controller.Emitter.ParticleCharge = v; });
            _emYaw = _ui.CreateLabeledSlider(content, "Поворот (°)", -180f, 180f, 0f, "F0", v => { if (_controller != null) { _controller.Emitter.YawDeg = v; _controller.ApplyEmitterSettings(); } });
            _emPitch = _ui.CreateLabeledSlider(content, "Наклон (°)", -45f, 45f, 0f, "F0", v => { if (_controller != null) { _controller.Emitter.PitchDeg = v; _controller.ApplyEmitterSettings(); } });

            _ui.CreateSectionTitle(content, "СЕТКА ДОЗИМЕТРОВ");
            _gridX = _ui.CreateLabeledSlider(content, "Кол-во по X", 1f, 6f, 3f, "F0", null, wholeNumbers: true);
            _gridZ = _ui.CreateLabeledSlider(content, "Кол-во по Z", 1f, 6f, 2f, "F0", null, wholeNumbers: true);
            _gridScale = _ui.CreateLabeledSlider(content, "Размер сфер", 0.6f, 2.2f, 1.55f, "F2", null);
            _gridSpace = _ui.CreateLabeledSlider(content, "Шаг (м)", 0.8f, 2.8f, 1.8f, "F2", null);

            var rebuildBtn = _ui.CreateButton("Кнопка_применить_сетку", content, "Применить сетку дозиметров", new Color(0.14f, 0.48f, 0.44f, 1f), out _);
            UguiFactory.WithLayout(rebuildBtn.gameObject, h: 28f);
            rebuildBtn.onClick.AddListener(() =>
            {
                if (_controller == null) return;
                _controller.RebuildDosimeterGrid(new DosimeterGridConfig
                {
                    CountX = Mathf.RoundToInt(_gridX.Slider.value),
                    CountZ = Mathf.RoundToInt(_gridZ.Slider.value),
                    SphereScale = _gridScale.Slider.value,
                    Spacing = _gridSpace.Slider.value,
                    CenterPosition = _controller.DosimeterGrid.CenterPosition
                });
            });

            _ui.CreateSectionTitle(content, "ДОБАВИТЬ ОБЪЕКТ");
            AddSpawnPair(content, "+ Свинцовый экран", InteractableKind.OpaqueShield, "+ Бетон (затухание)", InteractableKind.AttenuationShield);
            AddSpawnPair(content, "+ Зеркало", InteractableKind.ReflectiveMirror, "+ Электромагнит", InteractableKind.Electromagnet);
            AddSpawnPair(content, "+ Замедлитель", InteractableKind.ModeratorZone, "+ Дозиметр", InteractableKind.DosimeterSphere);
            AddSpawnPair(content, "+ Графит. стержень", InteractableKind.SecondaryEmitter, "+ Закрытая коробка", InteractableKind.ShieldedBox);
        }

        private void AddSpawnPair(Transform parent, string labelA, InteractableKind kindA, string labelB, InteractableKind kindB)
        {
            var row = _ui.CreateHorizontalRow("Строка_создания", parent, 26f, 6f);
            _ui.CreateButton($"Кнопка_{FormatKind(kindA)}", row.transform, labelA, UguiFactory.BgCard, out _)
                .onClick.AddListener(() => _controller?.SpawnObject(kindA, new Vector3(Random.Range(-2.5f, 2.5f), 0f, Random.Range(-1.5f, 2.0f))));
            _ui.CreateButton($"Кнопка_{FormatKind(kindB)}", row.transform, labelB, UguiFactory.BgCard, out _)
                .onClick.AddListener(() => _controller?.SpawnObject(kindB, new Vector3(Random.Range(-2.5f, 2.5f), 0f, Random.Range(-1.5f, 2.0f))));
        }

        private void BuildRightPanel()
        {
            var content = _ui.MakeScrollablePanel("Правая_панель_инспектора", _canvasRoot.transform,
                new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-332f, 44f), new Vector2(-10f, -62f), out _rightPanel);

            _ui.CreateSectionTitle(content, "ВЫБРАННЫЙ ОБЪЕКТ");

            _selTitleText = _ui.CreateText("Заголовок_выделения", content, "Нет выделения", 14, UguiFactory.AccentCyan, TextAnchor.MiddleLeft);
            UguiFactory.WithLayout(_selTitleText.gameObject, h: 22f);

            _selNoneText = _ui.CreateText("Подсказка_без_выделения", content,
                "Кликните мышью по объекту на стенде для выделения, перемещения и редактирования его физических параметров без паузы симуляции.",
                13, UguiFactory.TextMuted, TextAnchor.UpperLeft);
            UguiFactory.WithLayout(_selNoneText.gameObject, h: 76f);

            _selControlsGroup = _ui.CreateSubGroup("Группа_параметров_объекта", content);
            Transform root = _selControlsGroup.transform;

            _selEnabledToggle = _ui.CreateToggle(root, "Объект включен (активен)", val => EditSelected((ref EditablePropertySnapshot s) => s.IsEnabled = val));
            _selYaw = _ui.CreateLabeledSlider(root, "Поворот (°)", -180f, 180f, 0f, "F0", v => EditSelected((ref EditablePropertySnapshot s) => s.YawDeg = v));
            _selScale = _ui.CreateLabeledSlider(root, "Общий размер", 0.35f, 2.5f, 1f, "F2", v => EditSelected((ref EditablePropertySnapshot s) => s.Scale = new Vector3(v, v, s.Kind == InteractableKind.AttenuationShield ? s.Scale.z : v)));
            _selThick = _ui.CreateLabeledSlider(root, "Толщина блока (м)", 0.15f, 2.2f, 0.75f, "F2", v => EditSelected((ref EditablePropertySnapshot s) => s.Scale = new Vector3(s.Scale.x, s.Scale.y, v)));
            _thickRow = _selThick.Slider.transform.parent.gameObject;

            _concreteGroup = _ui.CreateSubGroup("Параметры_бетона", root);
            _concDensity = _ui.CreateLabeledSlider(_concreteGroup.transform, "Плотность ρ (г/см³)", 0.3f, 8.0f, 2.0f, "F2", v => EditSelected((ref EditablePropertySnapshot s) => s.Density = v));
            _concMu = _ui.CreateLabeledSlider(_concreteGroup.transform, "Коэфф. ослабления μ", 0.1f, 3.5f, 0.85f, "F2", v => EditSelected((ref EditablePropertySnapshot s) => s.AttenuationCoeff = v));

            _mirrorGroup = _ui.CreateSubGroup("Параметры_зеркала", root);
            _mirRefl = _ui.CreateLabeledSlider(_mirrorGroup.transform, "Отражение (R)", 0.2f, 1.0f, 0.98f, "F2", v => EditSelected((ref EditablePropertySnapshot s) => s.Reflectivity = v));

            _magnetGroup = _ui.CreateSubGroup("Параметры_магнита", root);
            _magStrength = _ui.CreateLabeledSlider(_magnetGroup.transform, "Сила поля B (Тл)", 0f, 5.0f, 2.0f, "F2", v => EditSelected((ref EditablePropertySnapshot s) => s.MagnetStrength = v));
            var polBtn = _ui.CreateButton("Кнопка_полярности", _magnetGroup.transform, FormatPolarity(1), UguiFactory.BgCard, out _magPolarityText);
            UguiFactory.WithLayout(polBtn.gameObject, h: 28f);
            polBtn.onClick.AddListener(() => EditSelected((ref EditablePropertySnapshot s) => { s.MagnetPolarity = s.MagnetPolarity >= 0 ? -1 : 1; _magPolarityText.text = FormatPolarity(s.MagnetPolarity); }));

            _moderatorGroup = _ui.CreateSubGroup("Параметры_замедлителя", root);
            _modGas = _ui.CreateLabeledSlider(_moderatorGroup.transform, "Плотность газа", 0.1f, 3.0f, 1.15f, "F2", v => EditSelected((ref EditablePropertySnapshot s) => s.ModeratorGasDensity = v));

            _dosimeterGroup = _ui.CreateSubGroup("Параметры_дозиметра", root);
            _dosDoseText = _ui.CreateText("Значение_дозы", _dosimeterGroup.transform, "Накопленная доза: 0.00 мЗв", 14, UguiFactory.AccentAmber, TextAnchor.MiddleLeft);
            UguiFactory.WithLayout(_dosDoseText.gameObject, h: 24f);

            _graphiteGroup = _ui.CreateSubGroup("Параметры_графита", root);
            _rodStatusText = _ui.CreateText("Статус_стержня", _graphiteGroup.transform, "Доза: 0.0 / 28.0\nСтатус: Накопление", 13, UguiFactory.TextMain, TextAnchor.UpperLeft);
            UguiFactory.WithLayout(_rodStatusText.gameObject, h: 38f);
            _rodThresh = _ui.CreateLabeledSlider(_graphiteGroup.transform, "Порог крит. дозы", 2f, 60f, 28f, "F1", v => EditSelected((ref EditablePropertySnapshot s) => { s.CriticalThreshold = v; UpdateLiveDoseReadout(in s, force: true); }));

            var delBtn = _ui.CreateButton("Кнопка_удалить_объект", root, "Удалить объект (Del)", new Color(0.58f, 0.18f, 0.18f, 1f), out _);
            UguiFactory.WithLayout(delBtn.gameObject, h: 30f);
            delBtn.onClick.AddListener(() => _controller?.DeleteSelectedObject());

            _selControlsGroup.SetActive(false);
        }

        private void BuildBottomHintAndAlert()
        {
            var hintBg = _ui.CreatePanel("Нижняя_подсказка", _canvasRoot.transform, UguiFactory.BgHeader,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(760f, 28f));
            var hintTxt = _ui.CreateText("Текст_подсказки", hintBg.transform,
                "ЛКМ: выбрать и перетащить по столу  |  Shift + ЛКМ: изменить высоту  |  Q / E: поворот объекта  |  Del: удалить",
                13, UguiFactory.TextMuted, TextAnchor.MiddleCenter);
            UguiFactory.StretchFill(hintTxt.rectTransform);

            _alertBannerText = _ui.CreateText("Баннер_оповещения", _canvasRoot.transform, "", 16, UguiFactory.AccentAmber, TextAnchor.MiddleCenter);
            UguiFactory.SetRect(_alertBannerText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -66f), new Vector2(620f, 32f));
            _alertBannerText.gameObject.SetActive(false);
        }

        private void HandleTelemetry(TelemetrySnapshot snap)
        {
            if (_telemetryText != null)
            {
                float gpuPct = Mathf.Clamp((snap.GpuFrameMs / 16.667f) * 100f, 0.5f, 100f);
                _telemetryText.text =
                    $"FPS: {snap.Fps:F0}  |  CPU: {snap.SimStepMs:F2} мс ({snap.CpuLoadPercent:F0}%)  |  GPU: {snap.GpuFrameMs:F2} мс ({gpuPct:F0}%)  |  Частицы: {snap.ActiveParticles}  |  Объекты: {snap.SimulatedObjects}";
            }

            if (_controller != null && _controller.SelectedObjectId > 0 && _rightPanel != null && _rightPanel.activeSelf
                && _controller.TryGetObjectSnapshot(_controller.SelectedObjectId, out var selected))
            {
                UpdateLiveDoseReadout(in selected, force: false);
            }
        }

        private void HandlePresetChanged(PresetScenario preset) => SyncAllControlsFromController();
        private void HandleSelectionChanged(int objectId) => RefreshInspectorPanel(objectId);

        private void HandleSecondaryActivated(int id, string name)
        {
            if (_alertBannerText == null) return;
            _alertBannerText.text = $"ВТОРИЧНАЯ ЭМИССИЯ АКТИВИРОВАНА: {name}";
            _alertBannerText.gameObject.SetActive(true);
            _alertTimer = 4.0f;
        }

        private void EditSelected(SnapshotMutator mutate)
        {
            if (_controller == null || _controller.SelectedObjectId <= 0) return;
            if (!_controller.TryGetObjectSnapshot(_controller.SelectedObjectId, out var s)) return;
            mutate(ref s);
            _controller.UpdateObjectProperties(s);
        }

        private void SyncAllControlsFromController()
        {
            if (_controller == null) return;
            _presetDropdown.SetValueWithoutNotify((int)_controller.CurrentPreset);
            _speedSlider.Set(_controller.SimulationSpeed);
            UpdatePauseButtonLabel();

            var e = _controller.Emitter;
            HighlightModeButton((int)e.Mode);
            if (_emCone.Slider != null) _emCone.Slider.interactable = (e.Mode == EmitterMode.Conical);
            _emRate.Set(e.EmissionRate);
            _emSpeed.Set(e.InitialSpeed);
            _emCone.Set(e.ConeHalfAngleDeg);
            _emLife.Set(e.BaseLifetime);
            _emVar.Set(e.LifetimeVariance);
            _emCharge.Set(e.ParticleCharge);
            _emYaw.Set(e.YawDeg);
            _emPitch.Set(e.PitchDeg);

            var g = _controller.DosimeterGrid;
            _gridX.Set(g.CountX);
            _gridZ.Set(g.CountZ);
            _gridScale.Set(g.SphereScale);
            _gridSpace.Set(g.Spacing);

            RefreshInspectorPanel(_controller.SelectedObjectId);
        }

        private void RefreshInspectorPanel(int objectId)
        {
            if (_controller == null || objectId <= 0 || !_controller.TryGetObjectSnapshot(objectId, out var s))
            {
                _selTitleText.text = "Нет выделения";
                _selNoneText.gameObject.SetActive(true);
                _selControlsGroup.SetActive(false);
                _lastDoseObjectId = -1;
                return;
            }

            _selNoneText.gameObject.SetActive(false);
            _selControlsGroup.SetActive(true);
            _selTitleText.text = $"{s.Name} ({FormatKind(s.Kind)})";

            _selEnabledToggle.SetIsOnWithoutNotify(s.IsEnabled);
            _selYaw.Set(NormalizeYaw(s.YawDeg));
            _selScale.Set(s.Scale.x);

            bool isConcrete = s.Kind == InteractableKind.AttenuationShield;
            _thickRow.SetActive(isConcrete);
            if (isConcrete) _selThick.Set(s.Scale.z);

            _concreteGroup.SetActive(isConcrete);
            _mirrorGroup.SetActive(s.Kind == InteractableKind.ReflectiveMirror);
            _magnetGroup.SetActive(s.Kind == InteractableKind.Electromagnet);
            _moderatorGroup.SetActive(s.Kind == InteractableKind.ModeratorZone);
            _dosimeterGroup.SetActive(s.Kind == InteractableKind.DosimeterSphere);
            _graphiteGroup.SetActive(s.Kind == InteractableKind.SecondaryEmitter);

            switch (s.Kind)
            {
                case InteractableKind.AttenuationShield: _concDensity.Set(s.Density); _concMu.Set(s.AttenuationCoeff); break;
                case InteractableKind.ReflectiveMirror:  _mirRefl.Set(s.Reflectivity); break;
                case InteractableKind.Electromagnet:     _magStrength.Set(s.MagnetStrength); _magPolarityText.text = FormatPolarity(s.MagnetPolarity); break;
                case InteractableKind.ModeratorZone:     _modGas.Set(s.ModeratorGasDensity); break;
                case InteractableKind.DosimeterSphere:   UpdateLiveDoseReadout(in s, force: true); break;
                case InteractableKind.SecondaryEmitter:  _rodThresh.Set(s.CriticalThreshold); UpdateLiveDoseReadout(in s, force: true); break;
            }

            LayoutRebuilder.MarkLayoutForRebuild(_selControlsGroup.GetComponent<RectTransform>());
        }

        private void UpdateLiveDoseReadout(in EditablePropertySnapshot s, bool force)
        {
            if (s.Kind != InteractableKind.DosimeterSphere && s.Kind != InteractableKind.SecondaryEmitter) return;

            bool changed = force || s.ObjectId != _lastDoseObjectId
                || Mathf.Abs(s.AccumulatedDose - _lastDoseValue) > 0.005f
                || Mathf.Abs(s.CriticalThreshold - _lastDoseThreshold) > 0.05f
                || s.IsSecondaryActive != _lastSecondaryActive;
            if (!changed) return;

            _lastDoseObjectId = s.ObjectId;
            _lastDoseValue = s.AccumulatedDose;
            _lastDoseThreshold = s.CriticalThreshold;
            _lastSecondaryActive = s.IsSecondaryActive;

            if (s.Kind == InteractableKind.DosimeterSphere && _dosDoseText != null)
                _dosDoseText.text = $"Накопленная доза: {s.AccumulatedDose:F2} мЗв";
            else if (s.Kind == InteractableKind.SecondaryEmitter && _rodStatusText != null)
            {
                string st = s.IsSecondaryActive ? "<color=#FF9933>АКТИВЕН (ВТОРИЧНАЯ ЭМИССИЯ)</color>" : "Накопление дозы";
                _rodStatusText.text = $"Доза: {s.AccumulatedDose:F1} / {s.CriticalThreshold:F1}\nСтатус: {st}";
            }
        }

        private void HighlightModeButton(int activeIdx)
        {
            for (int i = 0; i < _modeButtons.Length; i++)
            {
                if (_modeButtons[i] == null) continue;
                var img = _modeButtons[i].GetComponent<Image>();
                if (img != null) img.color = (i == activeIdx) ? new Color(0.14f, 0.56f, 0.72f, 1f) : UguiFactory.BgCard;
            }
        }

        private void UpdatePauseButtonLabel()
        {
            if (_pauseBtnText != null && _controller != null)
                _pauseBtnText.text = _controller.IsPaused ? "Продолжить" : "Пауза";
        }

        private static float NormalizeYaw(float yawDeg) => yawDeg > 180f ? yawDeg - 360f : yawDeg;
        private static string FormatPolarity(int polarity) => polarity >= 0 ? "Полярность: +1 (Вверх)" : "Полярность: -1 (Вниз)";

        private static string FormatKind(InteractableKind kind) => kind switch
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
}
