using System.Linq;
using NUnit.Framework;

namespace HumanXR.Tests
{
    /// <summary>The exhibit's right-grip views: which body systems each one shows.</summary>
    public class ExhibitViewTests
    {
        static readonly string[] Systems =
        {
            "skeletal", "muscular", "cardiac", "sensory", "arterial", "venous", "nervous", "respiratory",
            "digestive", "urinary", "lymphatic", "endocrine", "reproductive", "integumentary", "connective",
        };

        static string[] Shown(BodyView view) => Systems.Where(s => BodyPartsExhibit.Shows(view, s)).ToArray();

        [Test]
        public void FullHumanShowsEverything() => Assert.AreEqual(Systems.Length, Shown(BodyView.FullHuman).Length);

        [Test]
        public void SkeletonShowsOnlyBones() => CollectionAssert.AreEqual(new[] { "skeletal" }, Shown(BodyView.Skeleton));

        [Test]
        public void MusclesShowMusclesTendonsAndBones() =>
            CollectionAssert.AreEquivalent(new[] { "skeletal", "muscular", "connective" }, Shown(BodyView.Muscles));

        [TestCase("Glans penis", true)]
        [TestCase("Corpus cavernosum of penis", true)]
        [TestCase("Left testis", true)]
        [TestCase("Right epididymis", true)]
        [TestCase("Pubic hair", true)]
        [TestCase("Left testicular artery", false)]   // runs up into the abdomen: would make the blur huge
        [TestCase("Prostate", false)]
        [TestCase("Skin", false)]
        public void BlurCoversExternalGenitalsOnly(string part, bool covered) =>
            Assert.AreEqual(covered, ModestyBlur.IsCovered(part));

        [Test]
        public void OrgansHideSkinBonesAndMuscles()
        {
            var shown = Shown(BodyView.Organs);
            CollectionAssert.DoesNotContain(shown, "skeletal");
            CollectionAssert.DoesNotContain(shown, "muscular");
            CollectionAssert.DoesNotContain(shown, "integumentary");
            CollectionAssert.Contains(shown, "cardiac");
            CollectionAssert.Contains(shown, "digestive");
            CollectionAssert.Contains(shown, "arterial");
        }
    }
}
