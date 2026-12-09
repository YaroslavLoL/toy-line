using System.Collections.Generic;
using System.Text;
using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// 3D toys from primitives until M2's real models (M1.5-D2). Every part is a small model built from a recipe:
    /// cubes, spheres, cylinders and capsules in its family's material (Tin: metallic blue-grey, Plush: soft pink, Wood:
    /// warm brown). A toy is its three parts on a base in its owner's colour: the body on the base, the head on top,
    /// the tool in its right hand. Gold pips on the front of a part are its stars. An unknown part id gets a plain shape
    /// for its slot in its family's colour, so new parts never break the game. A toy faces −z (the camera) unless turned.
    /// Sizes are in table units: a cell of the board is 1 × 1.
    /// </summary>
    public static class ToyKit
    {
        public const float BaseHeight = 0.06f;
        public const float BaseRadius = 0.38f;
        public const float BodyHeight = 0.46f;
        public const string StarName = "Star";
        public const string BaseName = "Base";
        /// <summary>Tools are scaled up from their recipes: at true size they were hard to make out on the table.</summary>
        public const float ToolScale = 1.3f;

        /// <summary>Where each slot's part sits in a toy, relative to the toy's origin (the middle of its base, on the table).</summary>
        public static Vector3 SlotPosition(Slot slot)
        {
            switch (slot)
            {
                case Slot.Body: return new Vector3(0f, BaseHeight, 0f);
                case Slot.Head: return new Vector3(0f, BaseHeight + BodyHeight, 0f);
                default: return new Vector3(0.27f, BaseHeight + 0.2f, -0.02f);
            }
        }

        private enum Shape { Cube, Sphere, Cylinder, Capsule }

        // ---------------------------------------------------------------- whole toys

        /// <summary>A toy: base in <paramref name="baseColor"/>, then its body, head and tool, each with its stars.</summary>
        public static GameObject Toy(ToyBlueprint toy, Color baseColor, Transform parent)
        {
            var root = new GameObject("Toy");
            AddBase(root.transform, baseColor);
            PlacePart(toy.Body, root.transform);
            PlacePart(toy.Head, root.transform);
            PlacePart(toy.Tool, root.transform);
            root.transform.SetParent(parent, false);
            return root;
        }

        /// <summary>The base disc a toy stands on.</summary>
        public static GameObject AddBase(Transform toy, Color color)
        {
            var disc = Add(toy, Shape.Cylinder, new Vector3(0f, BaseHeight * 0.5f, 0f), new Vector3(BaseRadius * 2f, BaseHeight, BaseRadius * 2f), Mat(color, 0.1f, 0.45f));
            disc.name = BaseName;
            return disc;
        }

        /// <summary>Puts a part in its slot of a toy (or of a frame on a bench). Nothing for an empty stack.</summary>
        public static GameObject PlacePart(PartStack part, Transform toy)
        {
            if (part.IsEmpty) return null;
            var model = Build(part);
            model.transform.SetParent(toy, false);
            model.transform.localPosition = SlotPosition(part.Def.Slot);
            return model;
        }

        /// <summary>A part on its own (on the belt, in a hand): standing on the table, centred over its origin.</summary>
        public static GameObject Part(PartStack part, Transform parent)
        {
            var root = new GameObject(part.Def.Id);
            var model = Build(part);
            var bounds = Bounds(model);
            model.transform.SetParent(root.transform, false);
            model.transform.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
            root.transform.SetParent(parent, false);
            return root;
        }

        /// <summary>A boss: its own model, about twice a toy's size, on a red base.</summary>
        public static GameObject Boss(BossConfig boss, Transform parent)
        {
            var root = new GameObject("Boss " + (boss != null ? boss.Id : "?"));
            AddBase(root.transform, Look.Enemy).transform.localScale = new Vector3(BaseRadius * 3.6f, BaseHeight * 0.5f, BaseRadius * 3.6f);
            var t = new GameObject("Model").transform;
            t.SetParent(root.transform, false);
            t.localPosition = new Vector3(0f, BaseHeight, 0f);
            if (boss != null && boss.Id == "jack_in_the_box") JackInTheBox(t);
            else TinGeneral(t);
            root.transform.SetParent(parent, false);
            return root;
        }

        /// <summary>
        /// The bare wind-up key (M1.5-A5): a player with no toy fights as this. A little tin body on a base in the
        /// owner's colour, two dot eyes, a big brass key in its back.
        /// </summary>
        public static GameObject Key(Color baseColor, Transform parent)
        {
            var root = new GameObject("Wind-up Key");
            var t = root.transform;
            AddBase(t, baseColor);
            var tin = Palette.Of(Family.Tin);
            var brass = Mat(new Color32(214, 170, 72, 255), 0.7f, 0.6f);
            Add(t, Shape.Capsule, V(0, BaseHeight + .26f, 0), V(.34f, .52f, .3f), tin.Main);
            Add(t, Shape.Sphere, V(-.07f, BaseHeight + .38f, -.15f), V(.06f, .06f, .03f), Palette.Dark);
            Add(t, Shape.Sphere, V(.07f, BaseHeight + .38f, -.15f), V(.06f, .06f, .03f), Palette.Dark);
            Add(t, Shape.Cylinder, V(0, BaseHeight + .3f, .2f), V(.06f, .14f, .06f), brass, V(90, 0, 0));
            Add(t, Shape.Sphere, V(-.11f, BaseHeight + .3f, .3f), V(.18f, .14f, .05f), brass, V(0, 90, 0));
            Add(t, Shape.Sphere, V(.11f, BaseHeight + .3f, .3f), V(.18f, .14f, .05f), brass, V(0, 90, 0));
            t.SetParent(parent, false);
            return root;
        }

        /// <summary>Renderer bounds of a model and everything under it, in world space.</summary>
        public static Bounds Bounds(GameObject model)
        {
            var renderers = model.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(model.transform.position, Vector3.zero);
            var b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        /// <summary>What a model is made of, shape and colour of each piece in order: tells models apart in tests.</summary>
        public static string Signature(GameObject model)
        {
            var sb = new StringBuilder();
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>())
            {
                var filter = r.GetComponent<MeshFilter>();
                sb.Append(filter.sharedMesh.name).Append(':').Append(ColorUtility.ToHtmlStringRGB(r.sharedMaterial.color))
                    .Append('@').Append(r.transform.localPosition.ToString("F2")).Append(';');
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- parts

        /// <summary>Builds a part at the world origin in its slot's frame: a body stands on y = 0, a head sits on its neck at y = 0, a tool's grip is at the origin.</summary>
        private static GameObject Build(PartStack part)
        {
            var root = new GameObject(part.Def.Id);
            var t = root.transform;
            var f = Palette.Of(part.Def.Family);
            switch (part.Def.Id)
            {
                // heads
                case "knight_helmet":
                    Add(t, Shape.Cylinder, V(0, .15f, 0), V(.34f, .30f, .34f), f.Main);
                    Add(t, Shape.Sphere, V(0, .30f, 0), V(.34f, .22f, .34f), f.Main);
                    Add(t, Shape.Cube, V(0, .17f, -.165f), V(.24f, .04f, .03f), Palette.Dark);
                    Add(t, Shape.Cube, V(0, .44f, 0), V(.05f, .10f, .26f), Mat(new Color32(200, 72, 60, 255), 0f, .3f));
                    break;
                case "bear_head":
                    Add(t, Shape.Sphere, V(0, .18f, 0), V(.38f, .36f, .34f), f.Main);
                    Add(t, Shape.Sphere, V(-.14f, .34f, 0), V(.13f, .13f, .08f), f.Main);
                    Add(t, Shape.Sphere, V(.14f, .34f, 0), V(.13f, .13f, .08f), f.Main);
                    Add(t, Shape.Sphere, V(0, .12f, -.15f), V(.17f, .12f, .10f), f.Light);
                    Add(t, Shape.Sphere, V(0, .16f, -.2f), V(.06f, .045f, .04f), Palette.Dark);
                    Add(t, Shape.Sphere, V(-.07f, .23f, -.15f), V(.045f, .045f, .03f), Palette.Dark);
                    Add(t, Shape.Sphere, V(.07f, .23f, -.15f), V(.045f, .045f, .03f), Palette.Dark);
                    break;
                case "owl_head":
                    Add(t, Shape.Cube, V(0, .16f, 0), V(.36f, .32f, .32f), f.Main);
                    Add(t, Shape.Cylinder, V(-.085f, .2f, -.165f), V(.13f, .02f, .13f), Palette.White, V(90, 0, 0));
                    Add(t, Shape.Cylinder, V(.085f, .2f, -.165f), V(.13f, .02f, .13f), Palette.White, V(90, 0, 0));
                    Add(t, Shape.Cylinder, V(-.085f, .2f, -.18f), V(.06f, .01f, .06f), Palette.Dark, V(90, 0, 0));
                    Add(t, Shape.Cylinder, V(.085f, .2f, -.18f), V(.06f, .01f, .06f), Palette.Dark, V(90, 0, 0));
                    Add(t, Shape.Cube, V(0, .1f, -.17f), V(.05f, .05f, .05f), Mat(new Color32(232, 150, 60, 255), 0f, .3f), V(0, 0, 45));
                    Add(t, Shape.Cube, V(-.13f, .35f, 0), V(.06f, .09f, .06f), f.Dark, V(0, 0, 20));
                    Add(t, Shape.Cube, V(.13f, .35f, 0), V(.06f, .09f, .06f), f.Dark, V(0, 0, -20));
                    break;

                // bodies
                case "tin_can":
                    Add(t, Shape.Cylinder, V(0, .23f, 0), V(.40f, .46f, .40f), f.Main);
                    Add(t, Shape.Cylinder, V(0, .23f, 0), V(.41f, .16f, .41f), Mat(new Color32(70, 104, 150, 255), .5f, .5f));
                    Add(t, Shape.Cylinder, V(0, .02f, 0), V(.43f, .04f, .43f), f.Dark);
                    Add(t, Shape.Cylinder, V(0, .44f, 0), V(.43f, .04f, .43f), f.Dark);
                    break;
                case "plush_belly":
                    Add(t, Shape.Sphere, V(0, .23f, 0), V(.48f, .46f, .42f), f.Main);
                    Add(t, Shape.Sphere, V(0, .2f, -.13f), V(.28f, .28f, .18f), f.Light);
                    Add(t, Shape.Sphere, V(-.12f, .04f, -.08f), V(.16f, .08f, .2f), f.Dark);
                    Add(t, Shape.Sphere, V(.12f, .04f, -.08f), V(.16f, .08f, .2f), f.Dark);
                    break;
                case "wood_block":
                    Add(t, Shape.Cube, V(0, .225f, 0), V(.42f, .45f, .38f), f.Main);
                    Add(t, Shape.Cube, V(0, .455f, 0), V(.36f, .01f, .32f), f.Light);
                    Add(t, Shape.Cube, V(0, .31f, -.192f), V(.43f, .03f, .01f), f.Dark);
                    Add(t, Shape.Cube, V(0, .14f, -.192f), V(.43f, .03f, .01f), f.Dark);
                    break;

                // tools
                case "saw":
                    Add(t, Shape.Cube, V(0, 0, 0), V(.06f, .12f, .06f), Palette.Of(Family.Wood).Dark);
                    Add(t, Shape.Cube, V(0, .2f, -.02f), V(.025f, .28f, .14f), Palette.Steel);
                    for (int i = 0; i < 4; i++) Add(t, Shape.Cube, V(0, .1f + .06f * i, -.09f), V(.02f, .03f, .03f), Palette.Steel, V(45, 0, 0));
                    break;
                case "hammer":
                    Add(t, Shape.Cylinder, V(0, .1f, 0), V(.045f, .3f, .045f), Palette.Of(Family.Wood).Main);
                    Add(t, Shape.Cube, V(0, .27f, -.03f), V(.09f, .09f, .22f), f.Dark);
                    break;
                case "cork_popper":
                    Add(t, Shape.Cube, V(0, 0, 0), V(.05f, .13f, .06f), f.Dark);
                    Add(t, Shape.Cylinder, V(0, .08f, -.1f), V(.08f, .26f, .08f), f.Main, V(90, 0, 0));
                    Add(t, Shape.Cylinder, V(0, .08f, -.25f), V(.065f, .05f, .065f), Palette.Cork, V(90, 0, 0));
                    break;
                case "wrench":
                    Add(t, Shape.Cube, V(0, .12f, 0), V(.045f, .28f, .035f), f.Main);
                    Add(t, Shape.Cube, V(0, .28f, 0), V(.13f, .05f, .045f), f.Dark);
                    Add(t, Shape.Cube, V(-.05f, .32f, 0), V(.035f, .08f, .045f), f.Main);
                    Add(t, Shape.Cube, V(.05f, .32f, 0), V(.035f, .08f, .045f), f.Main);
                    break;
                case "slingshot":
                    Add(t, Shape.Cylinder, V(0, .06f, 0), V(.045f, .14f, .045f), f.Main);
                    Add(t, Shape.Cylinder, V(-.045f, .19f, 0), V(.04f, .15f, .04f), f.Main, V(0, 0, 25));
                    Add(t, Shape.Cylinder, V(.045f, .19f, 0), V(.04f, .15f, .04f), f.Main, V(0, 0, -25));
                    Add(t, Shape.Cube, V(0, .25f, 0), V(.13f, .018f, .018f), Palette.Rubber);
                    break;
                case "drum":
                    Add(t, Shape.Cylinder, V(0, .06f, -.03f), V(.2f, .12f, .2f), f.Light);
                    Add(t, Shape.Cylinder, V(0, .005f, -.03f), V(.215f, .02f, .215f), Palette.DrumRed);
                    Add(t, Shape.Cylinder, V(0, .115f, -.03f), V(.215f, .02f, .215f), Palette.DrumRed);
                    Add(t, Shape.Cylinder, V(.07f, .2f, 0), V(.02f, .18f, .02f), f.Dark, V(0, 0, 40));
                    Add(t, Shape.Sphere, V(.13f, .27f, 0), V(.045f, .045f, .045f), f.Dark);
                    break;

                default:
                    Fallback(t, part.Def.Slot, f);
                    break;
            }
            AddStars(root, part.Stars, part.Def.Slot);
            if (part.Def.Slot == Slot.Tool) t.localScale = Vector3.one * ToolScale;
            return root;
        }

        /// <summary>A plain shape for a part without a recipe: a ball of a head, a box of a body, a stick of a tool.</summary>
        private static void Fallback(Transform t, Slot slot, Palette.Set f)
        {
            switch (slot)
            {
                case Slot.Head: Add(t, Shape.Sphere, V(0, .17f, 0), V(.34f, .34f, .34f), f.Main); break;
                case Slot.Body: Add(t, Shape.Cube, V(0, .23f, 0), V(.4f, .46f, .36f), f.Main); break;
                default:
                    Add(t, Shape.Cylinder, V(0, .12f, 0), V(.05f, .26f, .05f), f.Dark);
                    Add(t, Shape.Cube, V(0, .27f, 0), V(.1f, .06f, .1f), f.Main);
                    break;
            }
        }

        /// <summary>One gold pip per star in a row on the part's front; a head's sit low, under the face.</summary>
        private static void AddStars(GameObject part, int stars, Slot slot)
        {
            if (stars <= 0) return;
            var b = Bounds(part);
            float y = slot == Slot.Head ? b.min.y + 0.05f : slot == Slot.Body ? b.center.y - 0.06f : b.center.y;
            const float step = 0.065f;
            for (int i = 0; i < stars; i++)
            {
                var pip = Add(part.transform, Shape.Sphere, new Vector3(b.center.x + (i - (stars - 1) * 0.5f) * step, y, b.min.z - 0.005f), V(.055f, .055f, .03f), Palette.Gold);
                pip.name = StarName;
            }
        }

        // ---------------------------------------------------------------- bosses

        private static void JackInTheBox(Transform t)
        {
            var red = Mat(new Color32(196, 60, 56, 255), 0f, .35f);
            var yellow = Mat(new Color32(240, 196, 70, 255), 0f, .35f);
            Add(t, Shape.Cube, V(0, .35f, 0), V(.8f, .7f, .8f), red);
            Add(t, Shape.Cube, V(0, .35f, -.401f), V(.5f, .5f, .01f), yellow);
            Add(t, Shape.Cylinder, V(.46f, .4f, 0), V(.08f, .12f, .08f), Palette.Steel, V(0, 0, 90));
            Add(t, Shape.Cube, V(.55f, .48f, 0), V(.04f, .2f, .04f), Palette.Steel);
            for (int i = 0; i < 4; i++) Add(t, Shape.Cylinder, V(0, .76f + .08f * i, 0), V(.3f, .03f, .3f), Palette.Steel);
            Add(t, Shape.Sphere, V(0, 1.22f, 0), V(.5f, .5f, .46f), Palette.White);
            Add(t, Shape.Sphere, V(0, 1.2f, -.24f), V(.11f, .11f, .1f), red);
            Add(t, Shape.Sphere, V(-.1f, 1.3f, -.2f), V(.07f, .07f, .04f), Palette.Dark);
            Add(t, Shape.Sphere, V(.1f, 1.3f, -.2f), V(.07f, .07f, .04f), Palette.Dark);
            Add(t, Shape.Cylinder, V(0, 1.5f, 0), V(.3f, .16f, .3f), yellow);
            Add(t, Shape.Sphere, V(0, 1.62f, 0), V(.12f, .12f, .12f), red);
        }

        private static void TinGeneral(Transform t)
        {
            var tin = Palette.Of(Family.Tin);
            var coat = Mat(new Color32(60, 80, 130, 255), .55f, .5f);
            Add(t, Shape.Cylinder, V(0, .45f, 0), V(.66f, .9f, .66f), coat);
            Add(t, Shape.Cylinder, V(0, .45f, 0), V(.67f, .08f, .67f), Palette.Gold);
            Add(t, Shape.Cube, V(-.38f, .86f, 0), V(.22f, .06f, .3f), Palette.Gold);
            Add(t, Shape.Cube, V(.38f, .86f, 0), V(.22f, .06f, .3f), Palette.Gold);
            Add(t, Shape.Sphere, V(0, 1.12f, 0), V(.46f, .46f, .44f), tin.Light);
            Add(t, Shape.Cube, V(0, 1.14f, -.22f), V(.3f, .05f, .02f), Palette.Dark);
            Add(t, Shape.Cylinder, V(0, 1.42f, 0), V(.36f, .26f, .36f), coat);
            Add(t, Shape.Cylinder, V(0, 1.3f, -.12f), V(.38f, .03f, .2f), Palette.Dark);
            Add(t, Shape.Capsule, V(0, 1.68f, 0), V(.09f, .3f, .09f), Mat(new Color32(200, 72, 60, 255), 0f, .3f));
            Add(t, Shape.Cube, V(.48f, .6f, -.1f), V(.04f, .8f, .08f), Palette.Steel, V(-15, 0, 0));
            Add(t, Shape.Cube, V(.48f, .2f, 0), V(.16f, .04f, .08f), Palette.Gold);
        }

        // ---------------------------------------------------------------- building blocks

        private static Vector3 V(float x, float y, float z) { return new Vector3(x, y, z); }

        /// <summary>
        /// One primitive piece of scenery (the table, the belt, a bench): <paramref name="size"/> is its full size, also
        /// for a cylinder, whose axis is its local y.
        /// </summary>
        public static GameObject Piece(Transform parent, PrimitiveType type, Vector3 position, Vector3 size, Material material, Vector3 euler = default(Vector3))
        {
            var shape = type == PrimitiveType.Sphere ? Shape.Sphere : type == PrimitiveType.Cylinder ? Shape.Cylinder
                : type == PrimitiveType.Capsule ? Shape.Capsule : Shape.Cube;
            return Add(parent, shape, position, size, material, euler);
        }

        private static GameObject Add(Transform parent, Shape shape, Vector3 position, Vector3 size, Material material, Vector3 euler = default(Vector3))
        {
            var go = new GameObject(shape.ToString());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(euler);
            // Unity's cylinder and capsule are 2 units tall.
            go.transform.localScale = shape == Shape.Cylinder || shape == Shape.Capsule ? new Vector3(size.x, size.y * 0.5f, size.z) : size;
            go.AddComponent<MeshFilter>().sharedMesh = Meshes.Get(shape);
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>Unity's primitive meshes, taken once from throwaway primitives.</summary>
        private static class Meshes
        {
            private static readonly Dictionary<Shape, Mesh> Cache = new Dictionary<Shape, Mesh>();

            public static Mesh Get(Shape shape)
            {
                Mesh mesh;
                if (Cache.TryGetValue(shape, out mesh) && mesh != null) return mesh;
                var type = shape == Shape.Cube ? PrimitiveType.Cube : shape == Shape.Sphere ? PrimitiveType.Sphere
                    : shape == Shape.Cylinder ? PrimitiveType.Cylinder : PrimitiveType.Capsule;
                var temp = GameObject.CreatePrimitive(type);
                mesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(temp);
                Cache[shape] = mesh;
                return mesh;
            }
        }

        // ---------------------------------------------------------------- materials

        private static readonly Dictionary<long, Material> Materials = new Dictionary<long, Material>();
        private static Material _template;

        /// <summary>
        /// A URP Lit material of this colour (cached): a copy of <c>Resources/ToyKitLit</c>, which also keeps the Lit
        /// shader in player builds; the editor finds the shader by name if the asset is missing. Only colour, metallic
        /// and smoothness change, never shader keywords, so nothing depends on variants a build might strip.
        /// </summary>
        public static Material Mat(Color color, float metallic, float smoothness)
        {
            Color32 c = color;
            long key = ((long)c.r << 32) | ((long)c.g << 24) | ((long)c.b << 16) | ((long)Mathf.RoundToInt(metallic * 100f) << 8) | (long)Mathf.RoundToInt(smoothness * 100f);
            Material m;
            if (Materials.TryGetValue(key, out m) && m != null) return m;
            if (_template == null) _template = Resources.Load<Material>("ToyKitLit") ?? new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m = new Material(_template) { name = "ToyKit " + ColorUtility.ToHtmlStringRGB(color) };
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            Materials[key] = m;
            return m;
        }

        /// <summary>The kit's colours: per family a main, dark and light material, and shared accents.</summary>
        public static class Palette
        {
            public sealed class Set
            {
                public Material Main;
                public Material Dark;
                public Material Light;
            }

            private static readonly Dictionary<Core.Family, Set> ByFamily = new Dictionary<Core.Family, Set>();

            public static Set Of(Core.Family family)
            {
                Set f;
                if (ByFamily.TryGetValue(family, out f) && f.Main != null) return f;
                var color = Look.Family(family);
                // Tin at metallic 0.7 reflected the dark room and looked black: half-metal, a touch lighter.
                if (family == Core.Family.Tin) color = Color.Lerp(color, Color.white, 0.12f);
                float metallic = family == Core.Family.Tin ? 0.45f : 0f;
                float smoothness = family == Core.Family.Tin ? 0.5f : family == Core.Family.Plush ? 0.12f : 0.28f;
                f = new Set
                {
                    Main = Mat(color, metallic, smoothness),
                    Dark = Mat(new Color(color.r * 0.62f, color.g * 0.62f, color.b * 0.62f, 1f), metallic, smoothness),
                    Light = Mat(Color.Lerp(color, Color.white, 0.45f), metallic, smoothness),
                };
                ByFamily[family] = f;
                return f;
            }

            public static Material Dark { get { return Mat(new Color32(34, 32, 38, 255), 0f, 0.4f); } }
            public static Material White { get { return Mat(new Color32(240, 238, 230, 255), 0f, 0.3f); } }
            public static Material Gold { get { return Mat(new Color32(245, 197, 66, 255), 0.7f, 0.7f); } }
            public static Material Steel { get { return Mat(new Color32(196, 204, 214, 255), 0.85f, 0.65f); } }
            public static Material Cork { get { return Mat(new Color32(204, 170, 120, 255), 0f, 0.2f); } }
            public static Material Rubber { get { return Mat(new Color32(70, 44, 44, 255), 0f, 0.3f); } }
            public static Material DrumRed { get { return Mat(new Color32(190, 66, 58, 255), 0f, 0.35f); } }
        }
    }
}
