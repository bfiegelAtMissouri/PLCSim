// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using System.Xml.Linq;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.L5X;

/// <summary>
/// Reads and writes Studio 5000 L5X project files (Rockwell's XML export format): the controller, its tags, its
/// programs and ladder routines, and the continuous task. PLCSim saves its projects as L5X, so a project can move
/// between PLCSim and Studio 5000. What is read and written so far is listed in GAPS.md.
/// </summary>
public static class L5xFile
{
    public static Controller Load(string xml) => Load(xml, out _);

    /// <summary>
    /// Reads an L5X project. What PLCSim does not support yet (a data type, a routine in another language, a task that
    /// is not continuous) is left out, and each thing left out is listed in <paramref name="warnings"/>, so a lab
    /// project still opens with the parts PLCSim can run.
    /// </summary>
    public static Controller Load(string xml, out List<string> warnings)
    {
        var notes = new List<string>();
        var document = XDocument.Parse(xml);
        var content = document.Root ?? throw new FormatException("The file is empty.");
        var controllerElement = content.Element("Controller") ?? throw new FormatException("The file has no Controller.");
        string processor = (string?)controllerElement.Attribute("ProcessorType") ?? "";
        var model = ControllerModel.All.FirstOrDefault(m => string.Equals(m.Catalog, processor, StringComparison.OrdinalIgnoreCase));
        if (null == model)
        {
            notes.Add($"The project is for a {(0 == processor.Length ? "controller of no stated type" : processor)}; PLCSim simulates it as a {ControllerModel.L16ER.Catalog}.");
            model = ControllerModel.L16ER;
        }
        var controller = new Controller(model) { Name = (string?)controllerElement.Attribute("Name") ?? "Controller" };
        if (controllerElement.Element("DataTypes")?.Elements("DataType").Any() == true)
        {
            notes.Add("User-defined data types are not supported yet; tags of those types are left out.");
        }
        ReadTags(controllerElement.Element("Tags"), controller.Tags, "controller", notes);
        foreach (var programElement in controllerElement.Element("Programs")?.Elements("Program") ?? [])
        {
            var program = new Program((string?)programElement.Attribute("Name") ?? "MainProgram")
            {
                MainRoutineName = (string?)programElement.Attribute("MainRoutineName") ?? "MainRoutine",
            };
            ReadTags(programElement.Element("Tags"), program.Tags, $"program {program.Name}", notes);
            foreach (var routineElement in programElement.Element("Routines")?.Elements("Routine") ?? [])
            {
                string routineName = (string?)routineElement.Attribute("Name") ?? "Routine";
                string type = (string?)routineElement.Attribute("Type") ?? "";
                if ("RLL" != type)
                {
                    notes.Add($"{program.Name}/{routineName} is a {LanguageName(type)} routine; only ladder routines are supported yet, so it is left out.");
                    continue;
                }
                var routine = new Routine(routineName);
                int number = 0;
                foreach (var rungElement in routineElement.Element("RLLContent")?.Elements("Rung") ?? [])
                {
                    string text = ((string?)rungElement.Element("Text") ?? "").Trim();
                    string comment = ((string?)rungElement.Element("Comment") ?? "").Trim();
                    try
                    {
                        routine.Rungs.Add(Rung.Parse(text, comment));
                    }
                    catch (FormatException exception)
                    {
                        notes.Add($"{program.Name}/{routineName} rung {number}: {exception.Message} The rung is left out.");
                    }
                    ++number;
                }
                program.Routines.Add(routine);
            }
            controller.Programs.Add(program);
        }
        ReadTasks(controllerElement.Element("Tasks"), controller, notes);
        warnings = notes;
        return controller;
    }

    private static string LanguageName(string type) => type switch
    {
        "FBD" => "Function Block Diagram",
        "ST" => "Structured Text",
        "SFC" => "Sequential Function Chart",
        _ => type,
    };

    /// <summary>
    /// Runs the programs the continuous task schedules, in its order. Programs only a periodic or event task schedules,
    /// and programs no task schedules, do not run.
    /// </summary>
    private static void ReadTasks(XElement? tasks, Controller controller, List<string> notes)
    {
        if (null == tasks)
        {
            return;
        }
        var order = new List<Program>();
        foreach (var task in tasks.Elements("Task"))
        {
            string name = (string?)task.Attribute("Name") ?? "";
            string type = (string?)task.Attribute("Type") ?? "";
            var scheduled = task.Element("ScheduledPrograms")?.Elements("ScheduledProgram")
                .Select(e => (string?)e.Attribute("Name") ?? "").ToList() ?? [];
            if ("CONTINUOUS" != type)
            {
                notes.Add($"Task {name} is a {type.ToLowerInvariant()} task; only the continuous task runs so far, so its programs ({string.Join(", ", scheduled)}) do not run.");
                continue;
            }
            controller.TaskName = 0 == name.Length ? controller.TaskName : name;
            foreach (string programName in scheduled)
            {
                var program = controller.Programs.FirstOrDefault(p => string.Equals(p.Name, programName, StringComparison.OrdinalIgnoreCase));
                if (null != program && !order.Contains(program))
                {
                    order.Add(program);
                }
            }
        }
        foreach (var program in controller.Programs)
        {
            program.Scheduled = order.Contains(program);
        }
        // Scheduled programs first, in the task's order; the others after them.
        var rest = controller.Programs.Where(p => !order.Contains(p)).ToList();
        controller.Programs.Clear();
        controller.Programs.AddRange(order);
        controller.Programs.AddRange(rest);
    }

    private static void ReadTags(XElement? tags, TagScope scope, string where, List<string> notes)
    {
        foreach (var element in tags?.Elements("Tag") ?? [])
        {
            string name = (string?)element.Attribute("Name") ?? "";
            string tagType = (string?)element.Attribute("TagType") ?? "Base";
            try
            {
                if ("Alias" == tagType)
                {
                    scope.AddAlias(name, (string?)element.Attribute("AliasFor") ?? throw new FormatException("an alias with no AliasFor"));
                    continue;
                }
                if ("Base" != tagType)
                {
                    notes.Add($"Tag {name} ({where}) is a {tagType.ToLowerInvariant()} tag, which is not supported yet; it is left out.");
                    continue;
                }
                string typeName = (string?)element.Attribute("DataType") ?? "";
                var type = StructType.Predefined(typeName);
                if (null == type)
                {
                    notes.Add($"Tag {name} ({where}) is a {typeName}, a data type not supported yet; it is left out.");
                    continue;
                }
                string dimensions = ((string?)element.Attribute("Dimensions") ?? "").Trim();
                int length = 0;
                if (dimensions.Length > 0 && !int.TryParse(dimensions, NumberStyles.Integer, CultureInfo.InvariantCulture, out length))
                {
                    notes.Add($"Tag {name} ({where}) is a multidimensional array ({dimensions}), not supported yet; it is left out.");
                    continue;
                }
                var tag = scope.Add(new Tag(name, type, length));
                tag.Description = ((string?)element.Element("Description") ?? "").Trim();
                if (StructType.String == type)
                {
                    ReadStrings(tag, element);
                    continue;
                }
                string? l5k = element.Elements("Data").FirstOrDefault(data => "L5K" == (string?)data.Attribute("Format"))?.Value;
                if (null != l5k)
                {
                    ReadL5k(tag, l5k);
                }
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException)
            {
                notes.Add($"Tag {name} ({where}) could not be read ({exception.Message}); it is left out.");
            }
        }
    }

    /// <summary>
    /// Reads a STRING tag's characters: from the String form of its data ('text' with a Length), or for an array from the
    /// L5K form ([[5,'Hello$00$00'],[3,'abc$00']]), where .LEN says how many of the characters count.
    /// </summary>
    private static void ReadStrings(Tag tag, XElement element)
    {
        var data = element.Elements("Data").ToList();
        if (!tag.IsArray && data.FirstOrDefault(d => "String" == (string?)d.Attribute("Format")) is { } single)
        {
            tag.Ref.SetText(StringText.Unquote(single.Value.Trim()));
            return;
        }
        string l5k = data.FirstOrDefault(d => "L5K" == (string?)d.Attribute("Format"))?.Value ?? "";
        int index = 0;
        foreach (System.Text.RegularExpressions.Match match in
            System.Text.RegularExpressions.Regex.Matches(l5k, @"([0-9]+)\s*,\s*'((?:\$.|[^'$])*)'", System.Text.RegularExpressions.RegexOptions.Singleline))
        {
            if (index >= Math.Max(1, tag.Length))
            {
                return;
            }
            string text = StringText.Unquote($"'{match.Groups[2].Value}'");
            int length = Math.Min(text.Length, int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
            new DataRef(tag.Data, index++ * tag.Type.Size, tag.Type).SetText(text[..length]);
        }
    }

    /// <summary>Reads a value in L5K form: a number for an atomic tag, [a,b,c] for a structure or an array.</summary>
    private static void ReadL5k(Tag tag, string text)
    {
        var values = text.Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var places = Places(tag).ToList();
        for (int i = 0; i < Math.Min(values.Length, places.Count); ++i)
        {
            if (!Operand.TryParseNumber(values[i], out double value, out _))
            {
                continue;
            }
            if (places[i].IsReal)
            {
                places[i].SetReal((float)value);
            }
            else
            {
                places[i].SetInteger((long)value);
            }
        }
    }

    /// <summary>The stored values of a tag in L5K order: each element, and in a structure each visible member that
    /// is not a bit, with the hidden status word first.</summary>
    private static IEnumerable<DataRef> Places(Tag tag)
    {
        for (int i = 0; i < Math.Max(1, tag.Length); ++i)
        {
            var element = new DataRef(tag.Data, i * tag.Type.Size, tag.Type);
            if (tag.Type is StructType structure)
            {
                foreach (var member in structure.Members.Where(member => member.Bit < 0))
                {
                    yield return element.Member(member);
                }
            }
            else
            {
                yield return element;
            }
        }
    }

    private static string WriteL5k(Tag tag)
    {
        if (StructType.String == tag.Type)
        {
            var strings = Enumerable.Range(0, Math.Max(1, tag.Length)).Select(i =>
            {
                string text = new DataRef(tag.Data, i * tag.Type.Size, tag.Type).GetText() ?? "";
                return $"[{text.Length},{StringText.Quote(text.PadRight(StructType.StringCapacity, '\0'))}]";
            });
            return tag.IsArray ? $"[{string.Join(',', strings)}]" : strings.First();
        }
        var values = Places(tag).Select(place => place.IsReal
            ? place.GetReal().ToString("R", CultureInfo.InvariantCulture)
            : place.GetInteger().ToString(CultureInfo.InvariantCulture)).ToList();
        return tag.IsArray || tag.Type is StructType ? $"[{string.Join(',', values)}]" : values[0];
    }

    /// <summary>The XML processing instruction that holds one patch lead, as its two jacks separated by a space. A
    /// program that does not know it, such as Studio 5000, must skip it by XML's rules (GAPS.md).</summary>
    private const string LeadInstruction = "PLCSim-lead";

    /// <summary>The patch leads saved in a project, to add to a station with <see cref="Station.Station.TryPatch"/>.</summary>
    public static List<(string From, string To)> LoadPatchLeads(string xml) => XDocument.Parse(xml).Root!.Nodes()
        .OfType<XProcessingInstruction>()
        .Where(instruction => LeadInstruction == instruction.Target)
        .Select(instruction => instruction.Data.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Where(jacks => 2 == jacks.Length)
        .Select(jacks => (jacks[0], jacks[1])).ToList();

    /// <summary>Writes the project as L5X, with the station's patch leads when a station is given.</summary>
    public static string Save(Controller controller, Station.Station? station = null)
    {
        var controllerElement = new XElement("Controller",
            new XAttribute("Use", "Target"),
            new XAttribute("Name", controller.Name),
            new XAttribute("ProcessorType", controller.Model.Catalog),
            new XAttribute("MajorRev", "38"),
            new XAttribute("MinorRev", "11"),
            new XElement("Tags", WriteTags(controller.Tags)),
            new XElement("Programs", controller.Programs.Select(WriteProgram)),
            new XElement("Tasks", new XElement("Task",
                new XAttribute("Name", controller.TaskName),
                new XAttribute("Type", "CONTINUOUS"),
                new XElement("ScheduledPrograms", controller.Programs.Where(program => program.Scheduled).Select(program =>
                    new XElement("ScheduledProgram", new XAttribute("Name", program.Name)))))));
        var root = new XElement("RSLogix5000Content",
            new XAttribute("SchemaRevision", "1.0"),
            new XAttribute("SoftwareRevision", "38.03"),
            new XAttribute("TargetName", controller.Name),
            new XAttribute("TargetType", "Controller"),
            new XAttribute("ContainsContext", "false"),
            station?.PatchLeads.Select(lead => new XProcessingInstruction(LeadInstruction, $"{lead.From} {lead.To}")),
            controllerElement);
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).ToString();
    }

    private static XElement WriteProgram(Program program) => new("Program",
        new XAttribute("Name", program.Name),
        new XAttribute("MainRoutineName", program.MainRoutineName),
        new XElement("Tags", WriteTags(program.Tags)),
        new XElement("Routines", program.Routines.Select(WriteRoutine)));

    private static XElement WriteRoutine(Routine routine) => new("Routine",
        new XAttribute("Name", routine.Name),
        new XAttribute("Type", "RLL"),
        new XElement("RLLContent", routine.Rungs.Select((rung, i) => new XElement("Rung",
            new XAttribute("Number", i),
            new XAttribute("Type", "N"),
            string.IsNullOrEmpty(rung.Comment) ? null : new XElement("Comment", new XCData(rung.Comment)),
            new XElement("Text", new XCData(rung.Text))))));

    private static IEnumerable<XElement> WriteTags(TagScope scope) => scope.Aliases
        .Select(alias => new XElement("Tag",
            new XAttribute("Name", alias.Key),
            new XAttribute("TagType", "Alias"),
            new XAttribute("AliasFor", alias.Value)))
        .Concat(WriteBaseTags(scope));

    private static IEnumerable<XElement> WriteBaseTags(TagScope scope) => scope.Tags
        .Where(tag => Tag.IsValidName(tag.Name))
        .Select(tag => new XElement("Tag",
            new XAttribute("Name", tag.Name),
            new XAttribute("TagType", "Base"),
            new XAttribute("DataType", tag.Type.Name),
            tag.IsArray ? new XAttribute("Dimensions", tag.Length) : null,
            string.IsNullOrEmpty(tag.Description) ? null : new XElement("Description", new XCData(tag.Description)),
            new XElement("Data", new XAttribute("Format", "L5K"), new XCData(WriteL5k(tag))),
            StructType.String == tag.Type && !tag.IsArray
                ? new XElement("Data", new XAttribute("Format", "String"), new XAttribute("Length", (tag.Ref.GetText() ?? "").Length),
                    new XCData(tag.Ref.Format()))
                : null));
}
