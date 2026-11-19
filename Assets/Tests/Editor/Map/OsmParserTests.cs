using HordeSimulator.Map;
using NUnit.Framework;

namespace HordeSimulator.Tests
{
    public class OsmParserTests
    {
        const string WayJson = @"{""elements"":[
          {""type"":""way"",""id"":10,""tags"":{""building"":""yes""},
           ""geometry"":[{""lat"":1.0,""lon"":1.0},{""lat"":1.0,""lon"":2.0},{""lat"":2.0,""lon"":2.0},{""lat"":2.0,""lon"":1.0},{""lat"":1.0,""lon"":1.0}]}]}";

        const string RelJson = @"{""elements"":[
          {""type"":""relation"",""id"":20,""tags"":{""type"":""multipolygon"",""building"":""yes""},
           ""members"":[
             {""type"":""way"",""ref"":1,""role"":""outer"",""geometry"":[{""lat"":0,""lon"":0},{""lat"":0,""lon"":4},{""lat"":4,""lon"":4},{""lat"":0,""lon"":0}]},
             {""type"":""way"",""ref"":2,""role"":""inner"",""geometry"":[{""lat"":1,""lon"":1},{""lat"":1,""lon"":2},{""lat"":2,""lon"":2},{""lat"":1,""lon"":1}]}]}]}";

        [Test]
        public void Parse_WayWithGeometry()
        {
            var d = OsmParser.Parse(WayJson);
            Assert.AreEqual(1, d.Ways.Count);
            Assert.AreEqual(5, d.Ways[0].Geometry.Count);
            Assert.IsTrue(d.Ways[0].IsClosed);
            Assert.AreEqual("yes", d.Ways[0].Tags["building"]);
        }

        [Test]
        public void Parse_RelationMembers()
        {
            var d = OsmParser.Parse(RelJson);
            Assert.AreEqual(1, d.Relations.Count);
            var r = d.Relations[0];
            Assert.AreEqual("multipolygon", r.Tags["type"]);
            Assert.AreEqual("outer", r.Members[0].Role);
            Assert.AreEqual("inner", r.Members[1].Role);
            Assert.Greater(r.Members[1].Geometry.Count, 0);
        }

        [Test]
        public void Parse_IgnoresNodes_AndMissingTags()
        {
            var d = OsmParser.Parse(@"{""elements"":[
              {""type"":""node"",""id"":1,""lat"":1,""lon"":1},
              {""type"":""way"",""id"":2,""geometry"":[{""lat"":1,""lon"":1},{""lat"":2,""lon"":2}]}]}");
            Assert.AreEqual(1, d.Ways.Count);
            Assert.AreEqual(0, d.Ways[0].Tags.Count);
            Assert.IsFalse(d.Ways[0].IsClosed);
        }

        [Test]
        public void Parse_InvalidJson_Throws()
        {
            Assert.Throws<OsmParseException>(() => OsmParser.Parse("<html>502"));
        }

        [Test]
        public void Parse_SkipsNullGeometryPoints()
        {
            var d = OsmParser.Parse(@"{""elements"":[
              {""type"":""way"",""id"":2,""geometry"":[{""lat"":1,""lon"":1},null,{""lat"":5},{""lat"":2,""lon"":2}]}]}");
            Assert.AreEqual(2, d.Ways[0].Geometry.Count);
        }
    }
}
