using System.Collections.Generic;
using RadiationSim.Core;
using UnityEngine;

namespace RadiationSim.Simulation
{
    public sealed class SceneInteractableView : MonoBehaviour
    {
        private readonly struct PoleTarget
        {
            public readonly Renderer Renderer;
            public readonly bool IsNorth;

            public PoleTarget(Renderer renderer, bool isNorth)
            {
                Renderer = renderer;
                IsNorth = isNorth;
            }
        }

        public int ObjectId { get; private set; }
        public IRadiationInteractable Model { get; private set; }

        private SelectionOutlineHighlighter _outline;
        private MaterialPropertyBlock _mpb;

        // Cached specialized visual renderers
        private Renderer _dosimeterCoreRenderer;
        private readonly List<Renderer> _graphiteIndicatorRenderers = new List<Renderer>();
        private Renderer _moderatorGasRenderer;
        private readonly List<PoleTarget> _magnetPoleTargets = new List<PoleTarget>();

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private static readonly Gradient DoseGradient = BuildDoseGradient();

        public void Bind(IRadiationInteractable model, Material outlineMaterial)
        {
            Model = model;
            ObjectId = model.Id;
            _mpb = new MaterialPropertyBlock();

            CacheVisualTargets();
            _outline = new SelectionOutlineHighlighter(transform, outlineMaterial);

            SyncToCore(true);
            RefreshVisualState(false);
        }

        public void SetSelected(bool selected)
        {
            _outline?.SetSelected(selected);
        }

        public void SyncToCore(bool force = false)
        {
            if (Model == null) return;
            if (!force && !transform.hasChanged) return;
            Model.SyncTransform(transform.position, transform.rotation, transform.localScale);
            transform.hasChanged = false;
        }

        public void RefreshVisualState(bool dynamicOnly = false)
        {
            if (Model == null) return;

            if (Model is DosimeterSensorModel dos && _dosimeterCoreRenderer != null)
            {
                float t = dos.NormalizedDose;
                Color c = DoseGradient.Evaluate(t);
                _mpb.Clear();
                _mpb.SetColor(BaseColorId, c);
                _mpb.SetColor(EmissionColorId, c * Mathf.Lerp(0.45f, 3.2f, t));
                _dosimeterCoreRenderer.SetPropertyBlock(_mpb);
            }
            else if (Model is SecondaryEmitterModel rod && _graphiteIndicatorRenderers.Count > 0)
            {
                float progress = Mathf.Clamp01(rod.AccumulatedDose / Mathf.Max(0.1f, rod.CriticalThreshold));
                float pulse = rod.IsActivated ? (1.0f + 0.35f * Mathf.Sin(Time.time * 7f)) : 1f;
                Color col = rod.IsActivated
                    ? new Color(1.0f, 0.38f, 0.05f, 1f)
                    : Color.Lerp(new Color(0.25f, 0.18f, 0.12f, 1f), new Color(1.0f, 0.55f, 0.08f, 1f), progress);
                float intensity = rod.IsActivated ? 4.5f * pulse : Mathf.Lerp(0.2f, 2.2f, progress);

                _mpb.Clear();
                _mpb.SetColor(BaseColorId, col);
                _mpb.SetColor(EmissionColorId, col * intensity);
                for (int i = 0; i < _graphiteIndicatorRenderers.Count; i++)
                {
                    _graphiteIndicatorRenderers[i].SetPropertyBlock(_mpb);
                }
            }
            else if (!dynamicOnly && Model is ModeratorZoneModel mod && _moderatorGasRenderer != null)
            {
                float alpha = mod.IsEnabled ? Mathf.Clamp(0.12f + mod.GasDensity * 0.16f, 0.08f, 0.55f) : 0.04f;
                float emit = mod.IsEnabled ? (0.6f + mod.GasDensity * 0.8f) : 0.1f;
                Color c = new Color(0.16f, 0.82f, 0.96f, alpha);
                _mpb.Clear();
                _mpb.SetColor(BaseColorId, c);
                _mpb.SetColor(EmissionColorId, new Color(0.15f, 0.78f, 0.95f, 1f) * emit);
                _moderatorGasRenderer.SetPropertyBlock(_mpb);
            }
            else if (!dynamicOnly && Model is ElectromagnetModel mag && _magnetPoleTargets.Count > 0)
            {
                bool active = mag.IsEnabled && Mathf.Abs(mag.StrengthTesla) > 0.01f && mag.Polarity != 0;
                float emitScale = active ? Mathf.Clamp(Mathf.Abs(mag.StrengthTesla) * 0.65f, 0.25f, 2.2f) : 0f;
                _mpb.Clear();
                for (int i = 0; i < _magnetPoleTargets.Count; i++)
                {
                    var target = _magnetPoleTargets[i];
                    bool isNorth = mag.Polarity < 0 ? !target.IsNorth : target.IsNorth;
                    Color baseCol = isNorth ? new Color(0.82f, 0.14f, 0.14f, 1f) : new Color(0.14f, 0.36f, 0.88f, 1f);
                    if (!active)
                    {
                        baseCol.r *= 0.42f;
                        baseCol.g *= 0.42f;
                        baseCol.b *= 0.42f;
                    }
                    Color emitCol = active ? baseCol * emitScale : Color.black;

                    _mpb.SetColor(BaseColorId, baseCol);
                    _mpb.SetColor(EmissionColorId, emitCol);
                    target.Renderer.SetPropertyBlock(_mpb);
                }
            }
        }

        private void CacheVisualTargets()
        {
            _dosimeterCoreRenderer = null;
            _graphiteIndicatorRenderers.Clear();
            _moderatorGasRenderer = null;
            _magnetPoleTargets.Clear();

            var renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                string n = renderers[i].gameObject.name;
                if (n.StartsWith("_Outline")) continue;
                if (n == "Dosimeter_SensorCore") _dosimeterCoreRenderer = renderers[i];
                else if (n.StartsWith("Graphite_ActiveIndicator")) _graphiteIndicatorRenderers.Add(renderers[i]);
                else if (n == "Moderator_GasVolume") _moderatorGasRenderer = renderers[i];
                else if (n == "Magnet_NorthPole") _magnetPoleTargets.Add(new PoleTarget(renderers[i], true));
                else if (n == "Magnet_SouthPole") _magnetPoleTargets.Add(new PoleTarget(renderers[i], false));
            }
        }

        private static Gradient BuildDoseGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.14f, 0.46f, 0.96f), 0.00f), // Safe Blue
                    new GradientColorKey(new Color(0.12f, 0.86f, 0.62f), 0.25f), // Low Teal/Green
                    new GradientColorKey(new Color(0.98f, 0.84f, 0.16f), 0.55f), // Moderate Yellow
                    new GradientColorKey(new Color(1.00f, 0.42f, 0.10f), 0.80f), // High Orange
                    new GradientColorKey(new Color(1.00f, 0.12f, 0.36f), 1.00f)  // Critical Magenta-Red
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, 1f)
                });
            return g;
        }
    }
}
