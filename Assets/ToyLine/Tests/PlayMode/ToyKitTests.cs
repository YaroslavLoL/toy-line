using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ToyLine.Game.Tests
{
    /// <summary>M1.5-D2: every part has its own model from primitives, toys assemble from any three parts, bosses are big.</summary>
    public class ToyKitTests
    {
        private GameData _data;
        private Transform _root;

        [UnitySetUp]
        public IEnumerator LoadMain()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _data = Object.FindAnyObjectByType<GameBoot>().Data;
            _root = new GameObject("ToyKit test").transform;
        }

        [TearDown]
        public void Clean()
        {
            if (_root != null) Object.Destroy(_root.gameObject);
        }

        private IEnumerable<PartDef> Parts { get { return _data.Catalog.All; } }

        [Test]
        public void EveryPart_HasItsOwnModel_ThatFitsACell()
        {
            var signatures = new Dictionary<string, string>();
            foreach (var def in Parts)
            {
                var model = ToyKit.Part(new PartStack(def, 1), _root);
                Assert.That(model.GetComponentsInChildren<MeshRenderer>().Length, Is.GreaterThanOrEqualTo(3), def.Id + ": more than a plain shape");
                var b = ToyKit.Bounds(model);
                Assert.That(b.size.x, Is.LessThan(0.9f), def.Id + " width");
                Assert.That(b.size.z, Is.LessThan(0.9f), def.Id + " depth");
                Assert.That(b.size.y, Is.InRange(0.1f, 0.6f), def.Id + " height");
                Assert.AreEqual(0f, b.min.y, 0.001f, def.Id + " stands on the table");
                // Without its star pip, every part looks different from every other.
                foreach (var pip in model.GetComponentsInChildren<Transform>().Where(t => t.name == ToyKit.StarName).ToList()) Object.DestroyImmediate(pip.gameObject);
                string sig = ToyKit.Signature(model);
                Assert.IsFalse(signatures.ContainsKey(sig), def.Id + " looks like " + (signatures.ContainsKey(sig) ? signatures[sig] : ""));
                signatures[sig] = def.Id;
            }
            Assert.AreEqual(Parts.Count(), signatures.Count);
        }

        [Test]
        public void StarsAreGoldPipsOnThePart([Values(1, 2, 3)] int stars)
        {
            foreach (var def in Parts)
            {
                var model = ToyKit.Part(new PartStack(def, stars), _root);
                Assert.AreEqual(stars, model.GetComponentsInChildren<Transform>().Count(t => t.name == ToyKit.StarName), def.Id);
            }
        }

        [Test]
        public void AnyHeadBodyAndTool_MakeAToy_WithTheBodyOnTheBase_TheHeadOnTop_AndTheToolAtTheSide()
        {
            int toys = 0;
            foreach (var head in _data.Catalog.Of(Slot.Head))
                foreach (var body in _data.Catalog.Of(Slot.Body))
                    foreach (var tool in _data.Catalog.Of(Slot.Tool))
                    {
                        var blueprint = new ToyBlueprint { Head = new PartStack(head, 3), Body = new PartStack(body, 2), Tool = new PartStack(tool, 1) };
                        var toy = ToyKit.Toy(blueprint, Look.PlayerColor(1), _root);
                        string name = head.Id + "+" + body.Id + "+" + tool.Id;
                        var bodyModel = ToyKit.Bounds(toy.transform.Find(body.Id).gameObject);
                        var headModel = ToyKit.Bounds(toy.transform.Find(head.Id).gameObject);
                        var toolModel = ToyKit.Bounds(toy.transform.Find(tool.Id).gameObject);
                        Assert.IsNotNull(toy.transform.Find(ToyKit.BaseName), name + ": base");
                        Assert.AreEqual(ToyKit.BaseHeight, bodyModel.min.y, 0.02f, name + ": body on the base");
                        Assert.That(headModel.min.y, Is.GreaterThan(bodyModel.max.y - 0.08f), name + ": head on top");
                        Assert.That(toolModel.center.x, Is.GreaterThan(0.15f), name + ": tool at the side");
                        var all = ToyKit.Bounds(toy);
                        Assert.That(all.size.y, Is.LessThan(1.25f), name + " height");
                        Assert.That(Mathf.Max(all.size.x, all.size.z), Is.LessThan(1f), name + " fits a cell");
                        Assert.AreEqual(6, toy.GetComponentsInChildren<Transform>().Count(t => t.name == ToyKit.StarName), name + " stars");
                        Object.Destroy(toy);
                        toys++;
                    }
            Assert.AreEqual(3 * 3 * 6, toys);
        }

        [Test]
        public void APartWithoutARecipe_GetsAShapeForItsSlot()
        {
            foreach (Slot slot in System.Enum.GetValues(typeof(Slot)))
            {
                var def = new PartDef { Id = "future_" + slot, Name = "Future", Family = Family.Plush, Slot = slot };
                var model = ToyKit.Part(new PartStack(def, 2), _root);
                Assert.That(model.GetComponentsInChildren<MeshRenderer>().Length, Is.GreaterThanOrEqualTo(1 + 2), slot.ToString());
            }
        }

        [Test]
        public void Bosses_AreTallerThanAnyToy()
        {
            foreach (var boss in _data.Balance.Bosses)
            {
                var model = ToyKit.Boss(boss, _root);
                Assert.That(ToyKit.Bounds(model).size.y, Is.GreaterThan(1.4f), boss.Id);
            }
        }
    }
}
