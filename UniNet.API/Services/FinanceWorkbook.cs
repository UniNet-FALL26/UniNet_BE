using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UniNet.Application.Services;

namespace UniNet.API.Services;

// Minimal, dependency-free Office Open XML workbook. All user strings are inline text,
// never formulas; amounts beyond Excel's 15-digit precision are retained as exact text.
public static class FinanceWorkbook
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static byte[] Create(IReadOnlyList<FinanceReportSheet> sheets)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Write(zip, "[Content_Types].xml", new XElement(C + "Types",
                new XElement(C + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(C + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                Override("/xl/workbook.xml","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                Override("/xl/styles.xml","application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"),
                sheets.Select((_,i) => Override($"/xl/worksheets/sheet{i+1}.xml","application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))));
            Write(zip, "_rels/.rels", new XElement(P + "Relationships", Relation("rId1","officeDocument","xl/workbook.xml")));
            Write(zip, "xl/workbook.xml", new XElement(S + "workbook", new XAttribute(XNamespace.Xmlns + "r",R),
                new XElement(S + "sheets", sheets.Select((sheet,i) => new XElement(S + "sheet", new XAttribute("name",sheet.Name),
                    new XAttribute("sheetId",i+1),new XAttribute(R+"id",$"rId{i+1}"))))));
            Write(zip, "xl/_rels/workbook.xml.rels", new XElement(P + "Relationships",
                sheets.Select((_,i) => Relation($"rId{i+1}","worksheet",$"worksheets/sheet{i+1}.xml")),
                Relation($"rId{sheets.Count+1}","styles","styles.xml")));
            Write(zip, "xl/styles.xml", XElement.Parse("""
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font></fonts>
                  <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF176B5B"/><bgColor indexed="64"/></patternFill></fill></fills>
                  <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/><xf numFmtId="3" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs>
                  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """));
            for (var i=0;i<sheets.Count;i++) WriteSheet(zip,sheets[i],i+1);
        }
        return output.ToArray();
    }

    private static XElement Override(string path,string type) => new(C+"Override",new XAttribute("PartName",path),new XAttribute("ContentType",type));
    private static XElement Relation(string id,string type,string target) => new(P+"Relationship",new XAttribute("Id",id),new XAttribute("Type",R.NamespaceName+"/"+type),new XAttribute("Target",target));
    private static void Write(ZipArchive zip,string path,XElement value)
    {
        using var stream = zip.CreateEntry(path,CompressionLevel.Fastest).Open();
        value.Save(stream);
    }
    private static string Col(int index)
    {
        var result = "";
        for (index++; index>0; index=(index-1)/26) result = (char)('A'+(index-1)%26)+result;
        return result;
    }
    private static string Clean(string value)
    {
        var result = new StringBuilder();
        for (int i=0; i<value.Length && result.Length<32767; i++)
        {
            var c=value[i];
            if (char.IsHighSurrogate(c) && i+1<value.Length && char.IsLowSurrogate(value[i+1]))
            {
                if (result.Length+2>32767) break;
                result.Append(c).Append(value[++i]);
            }
            else if (XmlConvert.IsXmlChar(c)) result.Append(c);
        }
        return result.ToString();
    }
    private static void WriteSheet(ZipArchive zip,FinanceReportSheet sheet,int index)
    {
        using var stream=zip.CreateEntry($"xl/worksheets/sheet{index}.xml",CompressionLevel.Fastest).Open();
        using var x=XmlWriter.Create(stream,new XmlWriterSettings{Encoding=new UTF8Encoding(false)});
        x.WriteStartDocument(); x.WriteStartElement("worksheet",S.NamespaceName);
        x.WriteStartElement("sheetViews",S.NamespaceName); x.WriteStartElement("sheetView",S.NamespaceName); x.WriteAttributeString("workbookViewId","0");
        x.WriteStartElement("pane",S.NamespaceName); x.WriteAttributeString("ySplit","1"); x.WriteAttributeString("topLeftCell","A2"); x.WriteAttributeString("activePane","bottomLeft"); x.WriteAttributeString("state","frozen"); x.WriteEndElement(); x.WriteEndElement(); x.WriteEndElement();
        x.WriteStartElement("cols",S.NamespaceName);
        for(int col=0;col<sheet.Headers.Length;col++)
        {
            x.WriteStartElement("col",S.NamespaceName); x.WriteAttributeString("min",(col+1).ToString()); x.WriteAttributeString("max",(col+1).ToString());
            x.WriteAttributeString("width",(index==1 ? new[]{48,36,95}[col] : Math.Clamp(sheet.Headers[col].Length+6,18,42)).ToString());
            x.WriteAttributeString("customWidth","1"); x.WriteEndElement();
        }
        x.WriteEndElement();
        x.WriteStartElement("sheetData",S.NamespaceName);
        void Row(object?[] values,int row,bool header)
        {
            x.WriteStartElement("row",S.NamespaceName); x.WriteAttributeString("r",row.ToString());
            for(int col=0;col<values.Length;col++)
            {
                var value=values[col]; if(value==null) continue;
                x.WriteStartElement("c",S.NamespaceName); x.WriteAttributeString("r",Col(col)+row);
                if(header) x.WriteAttributeString("s","1");
                var isNumeric=value is decimal or int or long or short;
                var text=value is decimal amount ? amount.ToString("0.############################", CultureInfo.InvariantCulture) : Convert.ToString(value,CultureInfo.InvariantCulture) ?? "";
                if(isNumeric && text.Count(char.IsDigit)<=15)
                {
                    // Report uses whole VND and integer counts/rates. Preserve unexpected fractional values.
                    if(!text.Contains('.')) x.WriteAttributeString("s","2");
                    x.WriteElementString("v",S.NamespaceName,text);
                }
                else
                {
                    x.WriteAttributeString("t","inlineStr"); x.WriteStartElement("is",S.NamespaceName); x.WriteStartElement("t",S.NamespaceName);
                    x.WriteAttributeString("xml","space","http://www.w3.org/XML/1998/namespace","preserve"); x.WriteString(Clean(text)); x.WriteEndElement(); x.WriteEndElement();
                }
                x.WriteEndElement();
            }
            x.WriteEndElement();
        }
        Row(sheet.Headers.Cast<object?>().ToArray(),1,true);
        for(var j=0;j<sheet.Rows.Count;j++) Row(sheet.Rows[j],j+2,false);
        x.WriteEndElement();
        if(index!=1) { x.WriteStartElement("autoFilter",S.NamespaceName); x.WriteAttributeString("ref",$"A1:{Col(sheet.Headers.Length-1)}{sheet.Rows.Count+1}"); x.WriteEndElement(); }
        x.WriteEndElement(); x.WriteEndDocument();
    }
}
