// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Serialization.Tests;

public class XmlContentComparerTests
{
    private const string Original =
        """<c xmlns="urn:a" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><b>x</b><b>y</b><name xsi:type="DV_TEXT">n</name><v xsi:type="DV_CODED_TEXT">t</v></c>""";

    [Theory]
    [InlineData("""<c xmlns="urn:b" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><name>n</name><b>x</b><b>y</b><v xsi:type="DV_CODED_TEXT">t</v></c>""", null)]
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><b>x</b><b>z</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v></c>""", "c[0]/b[1]: [y] became [z]")]
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><b>y</b><b>x</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v></c>""", "c[0]/b[0]: [x] became [y]")]
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><b>x</b><b>y</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v></c>""", "c[0]@id: [1] became []")]
    [InlineData("""<c id="1"><b>x</b><b>y</b><name>n</name><v>t</v></c>""", "c[0]/v[0]@xsi:type: [DV_CODED_TEXT] became []")]
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><b>x</b><b>y</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v><w/></c>""", "c[0]/w[0]: [] became []")]
    public void GivenTwoDocuments_WhenCompared_ThenOnlyAContentChangeIsReported(string actual, string? expected)
    {
        XmlContentComparer.FirstDifference(Encoding.UTF8.GetBytes(Original), actual).ShouldBe(expected);
    }

    [Fact]
    public void GivenAValueThatMovedBetweenSameNamedSiblings_WhenCompared_ThenTheMoveIsReported()
    {
        var difference = XmlContentComparer.FirstDifference("<c><i><a>1</a><b/></i><i><b/></i></c>"u8.ToArray(), "<c><i><b/></i><i><a>1</a><b/></i></c>");

        difference.ShouldBe("c[0]/i[0]/a[0]: [1] became []");
    }
}
