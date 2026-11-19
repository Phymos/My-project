using HordeSimulator.Presentation;
using NUnit.Framework;

namespace HordeSimulator.Tests
{
    /// <summary>Latitude / longitude text fields of the map selection screen.</summary>
    public class MapSelectPanelTests
    {
        [TestCase("41,03", 41.03)]
        [TestCase("41.03", 41.03)]
        [TestCase(" -73,999 ", -73.999)]
        [TestCase("29", 29.0)]
        public void Coordinate_AcceptsCommaAndDot(string text, double expected)
        {
            Assert.IsTrue(MapSelectPanel.TryParseCoordinate(text, -180, 180, out double v));
            Assert.AreEqual(expected, v, 1e-9);
        }

        [TestCase("abc")]
        [TestCase("")]
        [TestCase(null)]
        [TestCase("41,03,5")]
        [TestCase("NaN")]
        [TestCase("91")]
        public void Coordinate_RejectsInvalid_WithoutThrowing(string text)
        {
            Assert.IsFalse(MapSelectPanel.TryParseCoordinate(text, -85, 85, out _));
        }
    }
}
