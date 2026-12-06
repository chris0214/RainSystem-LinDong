using UdonSharp;
using UnityEngine;

namespace VRCSnow
{
    /// <summary>
    /// Movable, rotatable, scalable 3D snow exclusion / melt box (EasySnow BP_EasySnowMask equivalent).
    /// Assign up to 4 instances into VRCSnowWeatherController.maskZones to keep indoor patios,
    /// warm campfires, heated walkways, or semi-open alcoves cleanly free of snow.
    /// Inherits UdonSharpBehaviour so VRChat Worlds SDK3 never strips this component on upload.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VRCSnowMaskZone : UdonSharpBehaviour
    {
        [Tooltip("Enable or disable this snow exclusion/melt box.")]
        public bool maskEnabled = true;

        [Tooltip("Full box dimensions in local meters (multiplied by Transform lossyScale). Default (4,3,4) means a 4x3x4m box at scale 1.")]
        public Vector3 boxSize = new Vector3(4.0f, 3.0f, 4.0f);

        [Tooltip("Soft feathered melt transition width at box boundary (meters).")]
        [Range(0.05f, 3.0f)]
        public float edgeFalloff = 0.60f;

        public Vector4 GetPackedPositionYaw()
        {
            Vector3 pos = transform.position;
            float yawRad = transform.eulerAngles.y * Mathf.Deg2Rad;
            return new Vector4(pos.x, pos.y, pos.z, yawRad);
        }

        public Vector4 GetPackedExtentsFalloff()
        {
            if (!maskEnabled || !gameObject.activeInHierarchy)
            {
                return Vector4.zero;
            }

            Vector3 sc = transform.lossyScale;
            float hx = Mathf.Max(0.05f, Mathf.Abs(boxSize.x * sc.x) * 0.5f);
            float hy = Mathf.Max(0.05f, Mathf.Abs(boxSize.y * sc.y) * 0.5f);
            float hz = Mathf.Max(0.05f, Mathf.Abs(boxSize.z * sc.z) * 0.5f);
            float falloff = Mathf.Max(0.05f, edgeFalloff);
            return new Vector4(hx, hy, hz, falloff);
        }

        #if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Color fillCol = maskEnabled ? new Color(1.0f, 0.52f, 0.22f, 0.14f) : new Color(0.5f, 0.5f, 0.5f, 0.08f);
            Color wireCol = maskEnabled ? new Color(1.0f, 0.62f, 0.28f, 0.90f) : new Color(0.6f, 0.6f, 0.6f, 0.45f);

            Vector3 sc = transform.lossyScale;
            Vector3 fullSize = new Vector3(
                Mathf.Max(0.1f, Mathf.Abs(boxSize.x * sc.x)),
                Mathf.Max(0.1f, Mathf.Abs(boxSize.y * sc.y)),
                Mathf.Max(0.1f, Mathf.Abs(boxSize.z * sc.z))
            );
            Quaternion yawRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            Matrix4x4 oldMat = Gizmos.matrix;
            Gizmos.matrix = Matrix4x4.TRS(transform.position, yawRot, Vector3.one);

            Gizmos.color = fillCol;
            Gizmos.DrawCube(Vector3.zero, fullSize);
            Gizmos.color = wireCol;
            Gizmos.DrawWireCube(Vector3.zero, fullSize);

            if (maskEnabled && edgeFalloff > 0.05f)
            {
                Gizmos.color = new Color(1.0f, 0.78f, 0.42f, 0.35f);
                Gizmos.DrawWireCube(Vector3.zero, fullSize + Vector3.one * edgeFalloff);
            }

            Gizmos.matrix = oldMat;
        }
        #endif
    }
}
