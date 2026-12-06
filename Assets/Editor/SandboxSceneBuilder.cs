using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using RadiationSim.Simulation;
using RadiationSim.Interaction;
using RadiationSim.UI;

namespace RadiationSim.Editor
{
    public static class SandboxSceneBuilder
    {
        [MenuItem("RadiationSim/Build Materials, Prefabs and Scene")]
        public static void BuildAll()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            var materials = BuildMaterials();
            var prefabs = BuildPrefabs(materials);
            AssetDatabase.SaveAssets();

            BuildScene(materials, prefabs);
            AssetDatabase.SaveAssets();

            Debug.Log("[SandboxSceneBuilder] Built RadiationSandbox.unity, 10 prefabs, and URP materials.");
        }

        private static Dictionary<string, Material> BuildMaterials()
        {
            var particleMat = LoadOrCreateMaterial("Assets/Materials/Mat_ParticleInstanced.mat", Shader.Find("RadiationSim/ParticleInstanced"));
            if (particleMat != null)
            {
                particleMat.SetFloat("_GlowIntensity", 2.6f);
                particleMat.enableInstancing = true;
                EditorUtility.SetDirty(particleMat);
            }

            var outlineMat = LoadOrCreateMaterial("Assets/Materials/Mat_SelectionOutline.mat", Shader.Find("RadiationSim/SelectionOutline"));
            if (outlineMat != null)
            {
                outlineMat.SetColor("_OutlineColor", new Color(0.15f, 0.96f, 1.0f, 1.0f));
                outlineMat.SetFloat("_OutlineWidth", 0.024f);
                EditorUtility.SetDirty(outlineMat);
            }

            return new Dictionary<string, Material>
            {
                ["Particle"] = particleMat,
                ["Outline"] = outlineMat,
                ["Dosimeter_SensorCore"] = EnsureDynamicMat("Mat_DosimeterCoreDynamic", new Color(0.14f, 0.46f, 0.96f, 1f), new Color(0.14f, 0.46f, 0.96f) * 0.6f, 0.15f, 0.78f),
                ["Graphite_ActiveIndicator"] = EnsureDynamicMat("Mat_RodActiveDynamic", new Color(0.35f, 0.22f, 0.12f, 1f), Color.black, 0.15f, 0.75f),
                ["Moderator_GasVolume"] = EnsureDynamicMat("Mat_ModeratorGasDynamic", new Color(0.16f, 0.82f, 0.96f, 0.28f), new Color(0.14f, 0.78f, 0.95f) * 0.9f, 0.0f, 0.65f, transparent: true),
                ["Magnet_NorthPole"] = EnsureDynamicMat("Mat_MagnetNorthDynamic", new Color(0.82f, 0.14f, 0.14f, 1f), new Color(0.82f, 0.14f, 0.14f) * 0.5f, 0.25f, 0.65f),
                ["Magnet_SouthPole"] = EnsureDynamicMat("Mat_MagnetSouthDynamic", new Color(0.14f, 0.36f, 0.88f, 1f), new Color(0.14f, 0.36f, 0.88f) * 0.5f, 0.25f, 0.65f),
                ["Mirror_ReflectiveSurface"] = EnsureDynamicMat("Mat_MirrorPlatePolish", new Color(0.92f, 0.96f, 1.0f, 1f), Color.black, 1.0f, 0.97f, transparent: false, emissive: false)
            };
        }

        private static Dictionary<string, GameObject> BuildPrefabs(Dictionary<string, Material> materials)
        {
            (string model, bool collider, string[] matKeys)[] specs =
            {
                ("Lab_TestBench", false, null),
                ("Emitter_Rig", false, null),
                ("Shield_Opaque_Lead", true, null),
                ("Shield_Concrete_Block", true, null),
                ("Mirror_Optical", true, new[] { "Mirror_ReflectiveSurface" }),
                ("Magnet_Electromagnet", true, new[] { "Magnet_NorthPole", "Magnet_SouthPole" }),
                ("Moderator_Chamber", true, new[] { "Moderator_GasVolume" }),
                ("Dosimeter_Sphere", true, new[] { "Dosimeter_SensorCore" }),
                ("Graphite_Rod", true, new[] { "Graphite_ActiveIndicator" }),
                ("Shielded_Box", true, null)
            };

            var prefabs = new Dictionary<string, GameObject>(specs.Length);
            foreach (var (model, collider, matKeys) in specs)
                prefabs[model] = BuildPrefab(model, collider, materials, matKeys);

            return prefabs;
        }

        private static void BuildScene(Dictionary<string, Material> materials, Dictionary<string, GameObject> prefabs)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Static Camera
            var camGo = new GameObject("Главная камера");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 42f;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 120f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.055f, 0.072f, 0.098f, 1f);
            cam.allowHDR = true;
            var uacd = camGo.AddComponent<UniversalAdditionalCameraData>();
            uacd.renderPostProcessing = true;
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(0f, 10.6f, -11.4f);
            camGo.transform.LookAt(new Vector3(0f, 0.65f, 0.2f));

            // Key & Fill Lights
            var keyGo = new GameObject("Основной свет");
            var keyLight = keyGo.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.color = new Color(0.97f, 0.98f, 1.0f);
            keyLight.intensity = 1.45f;
            keyLight.shadows = LightShadows.Soft;
            keyGo.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

            var fillGo = new GameObject("Заполняющий свет");
            var fillLight = fillGo.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.color = new Color(0.55f, 0.70f, 0.92f);
            fillLight.intensity = 0.55f;
            fillLight.shadows = LightShadows.None;
            fillGo.transform.rotation = Quaternion.Euler(34f, 148f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.16f, 0.20f, 0.26f);

            // Global Volume + Bloom
            var volGo = new GameObject("Постобработка");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/RadiationVolumeProfile.asset");
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, "Assets/Settings/RadiationVolumeProfile.asset");
            }
            if (!profile.TryGet<Bloom>(out var bloom))
                bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.65f);
            bloom.scatter.Override(0.58f);
            EditorUtility.SetDirty(profile);
            vol.sharedProfile = profile;

            // Lab TestBench + Emitter Rig
            var benchInst = (GameObject)PrefabUtility.InstantiatePrefab(prefabs["Lab_TestBench"]);
            benchInst.name = "Лабораторный стенд";
            benchInst.transform.position = Vector3.zero;

            var emitterInst = (GameObject)PrefabUtility.InstantiatePrefab(prefabs["Emitter_Rig"]);
            emitterInst.name = "Излучатель радиации";
            emitterInst.transform.position = new Vector3(0f, 0f, -4.4f);

            // SimulationSystem
            var sysGo = new GameObject("Система симуляции");
            var simCtrl = sysGo.AddComponent<SimulationController>();
            var so = new SerializedObject(simCtrl);
            SetObjectRef(so, "particleInstancedMaterial", materials["Particle"]);
            SetObjectRef(so, "selectionOutlineMaterial", materials["Outline"]);
            SetObjectRef(so, "emitterRigInstance", emitterInst.transform);
            SetObjectRef(so, "leadShieldPrefab", prefabs["Shield_Opaque_Lead"]);
            SetObjectRef(so, "concreteShieldPrefab", prefabs["Shield_Concrete_Block"]);
            SetObjectRef(so, "opticalMirrorPrefab", prefabs["Mirror_Optical"]);
            SetObjectRef(so, "electromagnetPrefab", prefabs["Magnet_Electromagnet"]);
            SetObjectRef(so, "moderatorChamberPrefab", prefabs["Moderator_Chamber"]);
            SetObjectRef(so, "dosimeterSpherePrefab", prefabs["Dosimeter_Sphere"]);
            SetObjectRef(so, "graphiteRodPrefab", prefabs["Graphite_Rod"]);
            SetObjectRef(so, "shieldedBoxPrefab", prefabs["Shielded_Box"]);
            so.ApplyModifiedPropertiesWithoutUndo();

            var interact = sysGo.AddComponent<StaticCameraInteraction>();
            var soInt = new SerializedObject(interact);
            SetObjectRef(soInt, "simulationControllerSource", simCtrl);
            SetObjectRef(soInt, "targetCamera", cam);
            soInt.ApplyModifiedPropertiesWithoutUndo();

            // Isolated UI GameObject
            var uiGo = new GameObject("Интерфейс симуляции");
            var uiComp = uiGo.AddComponent<SimulationDebugUI>();
            var soUi = new SerializedObject(uiComp);
            SetObjectRef(soUi, "controllerSource", simCtrl);
            soUi.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, "Assets/Scenes/RadiationSandbox.unity");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/RadiationSandbox.unity", true) };
            PlayerSettings.productName = "RadiationSandbox";
        }

        private static Material LoadOrCreateMaterial(string path, Shader shader)
        {
            if (shader == null)
            {
                Debug.LogError($"[SandboxSceneBuilder] Shader not found for material '{path}'.");
                return null;
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            return mat;
        }

        private static Material EnsureDynamicMat(
            string name,
            Color baseCol,
            Color emitCol,
            float metallic,
            float smooth,
            bool transparent = false,
            bool emissive = true)
        {
            string path = $"Assets/Materials/{name}.mat";
            var mat = LoadOrCreateMaterial(path, Shader.Find("Universal Render Pipeline/Lit"));
            if (mat == null) return null;

            mat.SetColor("_BaseColor", baseCol);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smooth);

            if (emissive)
            {
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emitCol);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                mat.SetColor("_EmissionColor", Color.black);
            }

            if (transparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.renderQueue = 3000;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject BuildPrefab(
            string modelName,
            bool addCollider,
            Dictionary<string, Material> materials,
            string[] matKeys)
        {
            string fbxPath = $"Assets/Models/{modelName}.fbx";
            string prefabPath = $"Assets/Prefabs/{modelName}.prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (src == null)
            {
                Debug.LogError($"[SandboxSceneBuilder] Model asset not found at '{fbxPath}'.");
                return null;
            }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
            inst.name = modelName;

            var renderers = inst.GetComponentsInChildren<Renderer>(true);
            var bounds = new Bounds(Vector3.zero, Vector3.zero);
            bool hasBounds = false;

            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (matKeys != null)
                {
                    string rn = r.gameObject.name;
                    for (int k = 0; k < matKeys.Length; k++)
                    {
                        if (rn == matKeys[k] || rn.StartsWith(matKeys[k]))
                        {
                            r.sharedMaterial = materials[matKeys[k]];
                            break;
                        }
                    }
                }

                if (addCollider)
                {
                    if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                    else bounds.Encapsulate(r.bounds);
                }
            }

            if (addCollider && hasBounds)
            {
                var bc = inst.AddComponent<BoxCollider>();
                bc.center = inst.transform.InverseTransformPoint(bounds.center);
                bc.size = bounds.size;
            }

            var saved = PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
            Object.DestroyImmediate(inst);
            return saved;
        }

        private static void SetObjectRef(SerializedObject so, string propName, Object value)
        {
            var prop = so.FindProperty(propName);
            if (prop == null)
            {
                Debug.LogError($"[SandboxSceneBuilder] Serialized property '{propName}' not found on '{so.targetObject.name}'.");
                return;
            }
            prop.objectReferenceValue = value;
        }
    }
}
