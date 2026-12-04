using System.Collections.Generic;
using HordeSimulator.ECS;
using Unity.Collections;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Draws the civilians (city maps) as small bright white dots with GPU instancing, straight from
    /// their ECS positions every frame (no baked prefab needed). A few thousand at most.
    /// </summary>
    public class CivilianView : MonoBehaviour
    {
        public Color color = new Color(1f, 0.42f, 0.24f); // coral: reads on the daytime pavement, apart from the green horde
        public float scale = 0.55f;

        private Mesh _mesh;
        private Material _material;
        private readonly List<Matrix4x4> _batch = new List<Matrix4x4>(1023);
        private RenderParams _params;

        private void Start()
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
            _material = MaterialFactory.Instance(MaterialFactory.Unlit(color));
            _material.enableInstancing = true;
            _params = new RenderParams(_material) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
        }

        private void LateUpdate()
        {
            if (_mesh == null || !HordeBridge.IsReady) return;
            if (HordeSimulator.War.WarTrial.Active) return; // the battle draws its own townsfolk
            HordeBridge.Sync();
            if (HordeBridge.Game.HasCivilians == 0) return;

            var positions = HordeBridge.CivilianTransforms(Allocator.Temp);
            var s = new Vector3(scale, scale * 0.6f, scale);
            _batch.Clear();
            for (int i = 0; i < positions.Length; i++)
            {
                var p = positions[i].Position;
                _batch.Add(Matrix4x4.TRS(new Vector3(p.x, 0.3f, p.z), Quaternion.identity, s));
                if (_batch.Count == 1023)
                {
                    Graphics.RenderMeshInstanced(_params, _mesh, 0, _batch);
                    _batch.Clear();
                }
            }
            if (_batch.Count > 0) Graphics.RenderMeshInstanced(_params, _mesh, 0, _batch);
            positions.Dispose();
        }

        private void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }
    }
}
