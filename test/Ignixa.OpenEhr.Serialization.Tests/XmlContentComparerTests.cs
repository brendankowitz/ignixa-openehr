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
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><b>x</b><b>z</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v></c>""", "c/b: [x | y] became [x | z]")]
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><b>y</b><b>x</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v></c>""", "c/b: [x | y] became [y | x]")]
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><b>x</b><b>y</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v></c>""", "c@id: [1] became []")]
    [InlineData("""<c id="1"><b>x</b><b>y</b><name>n</name><v>t</v></c>""", "c/v@xsi:type: [DV_CODED_TEXT] became []")]
    [InlineData("""<c xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" id="1"><b>x</b><b>y</b><name>n</name><v xsi:type="DV_CODED_TEXT">t</v><w/></c>""", "c/w: [] became []")]
    public void GivenTwoDocuments_WhenCompared_ThenOnlyAContentChangeIsReported(string actual, string? expected)
    {
        XmlContentComparer.FirstDifference(Encoding.UTF8.GetBytes(Original), actual).ShouldBe(expected);
    }
}
