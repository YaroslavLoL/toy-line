using UnityEngine;
using UnityEngine.Rendering;

namespace ToyLine.Game
{
    /// <summary>
    /// The 3D scene the game is played in (M1.5-D1): a perspective camera looking down at the table at ~55°, a warm
    /// sun with soft shadows and ambient light from a three-colour gradient. Set up in code, so <c>Main.unity</c> keeps
    /// only a camera and <see cref="GameBoot"/>. The camera never moves during play; <see cref="Frame"/> aims it.
    /// The UI stays in the camera's space, in front of the world.
    /// </summary>
    public static class World3D
    {
        public const float FieldOfView = 30f;
        public const float Pitch = 55f;
        public static readonly Color Background = new Color32(30, 28, 33, 255);

        public static void Setup(Camera camera, Transform parent)
        {
            if (camera != null)
            {
                camera.orthographic = false;
                camera.fieldOfView = FieldOfView;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 200f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Background;
                Frame(camera, Vector3.zero, 20f, 12f);
            }

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.transform.SetParent(parent, false);
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.94f, 0.84f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.55f;
            sun.transform.rotation = Quaternion.Euler(58f, -32f, 0f);
            Sun = sun;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.64f, 0.72f);
            RenderSettings.ambientEquatorColor = new Color(0.46f, 0.42f, 0.40f);
            RenderSettings.ambientGroundColor = new Color(0.22f, 0.19f, 0.17f);
        }

        public static Light Sun { get; private set; }

        /// <summary>
        /// Aims the camera at <paramref name="center"/> (on the table) from the players' side, at <see cref="Pitch"/>,
        /// close enough that a <paramref name="width"/> × <paramref name="depth"/> area of the table fills the view at
        /// this screen's aspect.
        /// </summary>
        public static void Frame(Camera camera, Vector3 center, float width, float depth)
        {
            float vertical = camera.fieldOfView * Mathf.Deg2Rad * 0.5f;
            float horizontal = Mathf.Atan(Mathf.Tan(vertical) * Mathf.Max(0.1f, camera.aspect));
            float pitch = Pitch * Mathf.Deg2Rad;
            // The near edge of the area is the hardest to fit: it is closer to the camera by depth/2 · cos(pitch), and
            // depth/2 · sin(pitch) off the view's axis.
            float nearer = depth * 0.5f * Mathf.Cos(pitch);
            float forDepth = depth * 0.5f * Mathf.Sin(pitch) / Mathf.Tan(vertical) + nearer;
            float forWidth = width * 0.5f / Mathf.Tan(horizontal) + nearer;
            float distance = Mathf.Max(forDepth, forWidth);
            var rotation = Quaternion.Euler(Pitch, 0f, 0f);
            camera.transform.SetPositionAndRotation(center - rotation * Vector3.forward * distance, rotation);
        }

        /// <summary>
        /// Aims the camera (at <see cref="Pitch"/>, straight across the table) so that <paramref name="box"/> fills the
        /// part of the screen left free by the <paramref name="top"/>, <paramref name="bottom"/> and
        /// <paramref name="side"/> margins (fractions of the screen): as large as it fits, centred in that part.
        /// Perspective makes this nonlinear, so it is solved by rounds of "move closer or back, then pan", which settle
        /// in a few rounds.
        /// </summary>
        public static void Fit(Camera camera, Bounds box, float top, float bottom, float side)
        {
            var rotation = Quaternion.Euler(Pitch, 0f, 0f);
            var forward = rotation * Vector3.forward;
            var up = rotation * Vector3.up;
            var right = rotation * Vector3.right;
            var corners = new Vector3[8];
            for (int i = 0; i < 8; i++)
                corners[i] = new Vector3((i & 1) == 0 ? box.min.x : box.max.x, (i & 2) == 0 ? box.min.y : box.max.y, (i & 4) == 0 ? box.min.z : box.max.z);
            float wantW = Mathf.Max(0.1f, 1f - 2f * side);
            float wantH = Mathf.Max(0.1f, 1f - top - bottom);
            float wantMidY = bottom + wantH * 0.5f;
            float tan = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            var center = box.center;
            float distance = Mathf.Max(box.size.x, box.size.z) * 2f;
            for (int round = 0; round < 40; round++)
            {
                camera.transform.SetPositionAndRotation(center - forward * distance, rotation);
                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                foreach (var corner in corners)
                {
                    var v = camera.WorldToViewportPoint(corner);
                    minX = Mathf.Min(minX, v.x);
                    maxX = Mathf.Max(maxX, v.x);
                    minY = Mathf.Min(minY, v.y);
                    maxY = Mathf.Max(maxY, v.y);
                }
                float scale = Mathf.Max((maxX - minX) / wantW, (maxY - minY) / wantH);
                float height = 2f * distance * tan;
                float width = height * Mathf.Max(0.1f, camera.aspect);
                float panX = ((minX + maxX) * 0.5f - 0.5f) * width;
                float panY = ((minY + maxY) * 0.5f - wantMidY) * height;
                center += right * panX + up * panY;
                distance *= scale;
                if (Mathf.Abs(scale - 1f) < 0.0005f && Mathf.Abs(panX) + Mathf.Abs(panY) < 0.001f) break;
            }
            camera.transform.SetPositionAndRotation(center - forward * distance, rotation);
        }
    }
}
