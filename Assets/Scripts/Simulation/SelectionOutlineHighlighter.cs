using System.Collections.Generic;
using UnityEngine;

namespace RadiationSim.Simulation
{
    /// <summary>
    /// Renders a clean inverted-hull selection outline around all mesh children of a selected object.
    /// </summary>
    internal sealed class SelectionOutlineHighlighter
    {
        private readonly Transform _root;
        private readonly Material _outlineMaterial;
        private readonly List<GameObject> _outlineObjects = new List<GameObject>();
        private bool _built;

        public SelectionOutlineHighlighter(Transform root, Material outlineMaterial)
        {
            _root = root;
            _outlineMaterial = outlineMaterial;
        }

        public void SetSelected(bool selected)
        {
            if (selected && !_built)
                BuildOutlineMeshes();

            for (int i = 0; i < _outlineObjects.Count; i++)
            {
                if (_outlineObjects[i] != null)
                    _outlineObjects[i].SetActive(selected);
            }
        }

        private void BuildOutlineMeshes()
        {
            _built = true;
            if (_root == null || _outlineMaterial == null) return;

            var filters = _root.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf.gameObject.name.StartsWith("_Outline")) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mf.sharedMesh == null) continue;

                // Skip translucent glass/gas panes so outline frames the solid structural frame cleanly
                if (mr.sharedMaterial != null && mr.sharedMaterial.HasProperty("_Surface") && mr.sharedMaterial.GetFloat("_Surface") > 0.5f)
                    continue;

                var outlineGo = new GameObject("_Outline_" + mf.gameObject.name);
                outlineGo.transform.SetParent(mf.transform, false);
                outlineGo.layer = mf.gameObject.layer;

                var omf = outlineGo.AddComponent<MeshFilter>();
                omf.sharedMesh = mf.sharedMesh;

                var omr = outlineGo.AddComponent<MeshRenderer>();
                int subMeshCount = mf.sharedMesh.subMeshCount;
                if (subMeshCount > 1)
                {
                    var mats = new Material[subMeshCount];
                    for (int s = 0; s < subMeshCount; s++)
                        mats[s] = _outlineMaterial;
                    omr.sharedMaterials = mats;
                }
                else
                {
                    omr.sharedMaterial = _outlineMaterial;
                }

                omr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                omr.receiveShadows = false;

                outlineGo.SetActive(false);
                _outlineObjects.Add(outlineGo);
            }
        }
    }
}
