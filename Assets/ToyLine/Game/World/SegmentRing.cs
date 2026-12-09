using UnityEngine;
using UnityEngine.Rendering;

namespace ToyLine.Game
{
    /// <summary>
    /// A ring of short bars lying on the table (M1.5-A5): under a hero in their player's colour, around a downed hero
    /// as the wind-up's progress (the first part of the ring lit), the aim mark. Cast no shadows. Sizes in table units.
    /// </summary>
    public sealed class SegmentRing
    {
        private readonly Transform _root;
        private readonly Renderer[] _segments;
        private readonly Material[] _shown;

        public SegmentRing(Transform parent, string name, int count, float radius, float width, float height = 0.02f)
        {
            _root = new GameObject(name).transform;
            _root.SetParent(parent, false);
            _segments = new Renderer[count];
            _shown = new Material[count];
            float length = 2f * Mathf.PI * radius / count * 0.72f;
            var material = ToyKit.Mat(Color.white, 0f, 0.2f);
            for (int i = 0; i < count; i++)
            {
                float angle = 360f * i / count;
                float rad = angle * Mathf.Deg2Rad;
                var position = new Vector3(Mathf.Sin(rad) * radius, height * 0.5f, Mathf.Cos(rad) * radius);
                // Euler(0, a, 0) turns the bar's length (local x) along the circle at that point.
                var piece = ToyKit.Piece(_root, PrimitiveType.Cube, position, new Vector3(length, height, width), material, new Vector3(0f, angle, 0f));
                piece.name = "Segment " + i;
                var r = piece.GetComponent<Renderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                _segments[i] = r;
                _shown[i] = material;
            }
        }

        public Transform Root { get { return _root; } }
        public int Count { get { return _segments.Length; } }

        public bool Visible
        {
            get { return _root.gameObject.activeSelf; }
            set { if (_root.gameObject.activeSelf != value) _root.gameObject.SetActive(value); }
        }

        /// <summary>The whole ring in one colour.</summary>
        public void Set(Color color) { Set(1f, color, color); }

        /// <summary>The first <paramref name="fill"/> of the ring (clockwise from the far side) in <paramref name="on"/>, the rest in <paramref name="off"/>.</summary>
        public void Set(float fill, Color on, Color off)
        {
            int lit = Mathf.RoundToInt(Mathf.Clamp01(fill) * _segments.Length);
            var onMat = ToyKit.Mat(on, 0f, 0.2f);
            var offMat = ToyKit.Mat(off, 0f, 0.2f);
            for (int i = 0; i < _segments.Length; i++)
            {
                var m = i < lit ? onMat : offMat;
                if (_shown[i] == m) continue;
                _shown[i] = m;
                _segments[i].sharedMaterial = m;
            }
        }

        /// <summary>How many segments show <paramref name="color"/> (tests).</summary>
        public int Lit(Color color)
        {
            var m = ToyKit.Mat(color, 0f, 0.2f);
            int n = 0;
            foreach (var s in _shown) if (s == m) n++;
            return n;
        }

        public void Destroy() { Object.Destroy(_root.gameObject); }
    }
}
