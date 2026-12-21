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
        ReadDataTypes(controllerElement.Element("DataTypes"), controller.UserTypes, notes);
        foreach (var definition in controllerElement.Element("AddOnInstructionDefinitions")?.Elements() ?? [])
        {
            notes.Add($"The Add-On Instruction {(string?)definition.Attribute("Name")} is not supported yet; rungs that use it do not verify.");
        }
        controller.FaultHandlerName = NameOf(controllerElement, "MajorFaultProgram");
        controller.PowerUpHandlerName = NameOf(controllerElement, "PowerLossProgram");
        ReadTags(controllerElement.Element("Tags"), controller.Tags, controller.UserTypes, "controller", notes);
        foreach (var programElement in controllerElement.Element("Programs")?.Elements("Program") ?? [])
        {
            var program = new Program((string?)programElement.Attribute("Name") ?? "MainProgram")
            {
                MainRoutineName = (string?)programElement.Attribute("MainRoutineName") ?? "MainRoutine",
                FaultRoutineName = NameOf(programElement, "FaultRoutineName"),
                Disabled = "true" == (string?)programElement.Attribute("Disabled"),
            };
            ReadTags(programElement.Element("Tags"), program.Tags, controller.UserTypes, $"program {program.Name}", notes);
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

    /// <summary>A name attribute, or null when it is missing or empty.</summary>
    private static string? NameOf(XElement element, string attribute) =>
        (string?)element.Attribute(attribute) is { Length: > 0 } name ? name : null;

    /// <summary>Reads the user-defined types. A type may use one that stands after it in the file, so types are read
    /// again until no more can be.</summary>
    private static void ReadDataTypes(XElement? types, UserTypes into, List<string> notes)
    {
        var waiting = types?.Elements("DataType").ToList() ?? [];
        while (waiting.Count > 0)
        {
            var problems = new Dictionary<XElement, string>();
            foreach (var element in waiting)
            {
                try
                {
                    into.Add(ReadDataType(element, into));
                }
                catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
                {
                    problems[element] = exception.Message;
                }
            }
            if (problems.Count == waiting.Count)
            {
                notes.AddRange(problems.Select(p => $"The data type {(string?)p.Key.Attribute("Name")} could not be read ({p.Value}); it is left out."));
                return;
            }
            waiting = [.. problems.Keys];
        }
    }

    private static StructType ReadDataType(XElement element, UserTypes known)
    {
        var builder = new UserTypeBuilder((string?)element.Attribute("Name") ?? "");
        foreach (var member in element.Element("Members")?.Elements("Member") ?? [])
        {
            string name = (string?)member.Attribute("Name") ?? "";
            string typeName = (string?)member.Attribute("DataType") ?? "";
            string description = ((string?)member.Element("Description") ?? "").Trim();
            if ("BIT" == typeName)
            {
                builder.AddBit(name, (string?)member.Attribute("Target") ?? "",
                    int.Parse((string?)member.Attribute("BitNumber") ?? "0", CultureInfo.InvariantCulture), description);
                continue;
            }
            var type = known.Find(typeName) ?? throw new FormatException($"it has a member of type {typeName}, which is not supported");
            builder.Add(name, type, int.Parse((string?)member.Attribute("Dimension") ?? "0", CultureInfo.InvariantCulture), description,
                "true" == (string?)member.Attribute("Hidden"));
        }
        return builder.Build(((string?)element.Element("Description") ?? "").Trim(), "StringFamily" == (string?)element.Attribute("Family"));
    }

    /// <summary>
    /// Reads the tasks, and puts the programs in the order they run. An event task is kept, but its programs do not run,
    /// and neither do programs no task schedules.
    /// </summary>
    private static void ReadTasks(XElement? tasks, Controller controller, List<string> notes)
    {
        if (null == tasks)
        {
            return;
        }
        controller.Tasks.Clear();
        var order = new List<Program>();
        foreach (var element in tasks.Elements("Task"))
        {
            string name = (string?)element.Attribute("Name") ?? "";
            var kind = ((string?)element.Attribute("Type") ?? "").ToUpperInvariant() switch
            {
                "PERIODIC" => TaskKind.Periodic,
                "EVENT" => TaskKind.Event,
                _ => TaskKind.Continuous,
            };
            var task = new ControllerTask(0 == name.Length ? "MainTask" : name, kind);
            task.PeriodMicroseconds = Milliseconds(element, "Rate", task.PeriodMicroseconds);
            task.WatchdogMicroseconds = Milliseconds(element, "Watchdog", task.WatchdogMicroseconds);
            task.Priority = int.TryParse((string?)element.Attribute("Priority"), CultureInfo.InvariantCulture, out int priority) ? priority : task.Priority;
            task.Inhibited = "true" == (string?)element.Attribute("InhibitTask");
            controller.Tasks.Add(task);
            var scheduled = element.Element("ScheduledPrograms")?.Elements("ScheduledProgram")
                .Select(e => (string?)e.Attribute("Name") ?? "").ToList() ?? [];
            if (TaskKind.Event == kind)
            {
                notes.Add($"Task {name} is an event task, which PLCSim does not run yet, so its programs ({string.Join(", ", scheduled)}) do not run.");
            }
            foreach (string programName in scheduled)
            {
                var program = controller.Programs.FirstOrDefault(p => string.Equals(p.Name, programName, StringComparison.OrdinalIgnoreCase));
                if (null != program && !order.Contains(program))
                {
                    program.Task = task;
                    order.Add(program);
                }
            }
        }
        foreach (var program in controller.Programs)
        {
            program.Scheduled = order.Contains(program);
        }
        // Scheduled programs first, in their tasks' order; the others after them.
        var rest = controller.Programs.Where(p => !order.Contains(p)).ToList();
        controller.Programs.Clear();
        controller.Programs.AddRange(order);
        controller.Programs.AddRange(rest);
    }

    private static long Milliseconds(XElement element, string attribute, long otherwise) =>
        double.TryParse((string?)element.Attribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value > 0
            ? (long)Math.Round(value * 1000)
            : otherwise;

    private static void ReadTags(XElement? tags, TagScope scope, UserTypes types, string where, List<string> notes)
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
                var type = types.Find(typeName);
                if (null == type)
                {
                    notes.Add($"Tag {name} ({where}) is a {typeName}, a data type not supported yet; it is left out.");
                    continue;
                }
                var dimensions = ((string?)element.Attribute("Dimensions") ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
                    .Select(d => int.Parse(d, CultureInfo.InvariantCulture)).ToArray();
                var tag = scope.Add(new Tag(name, type, dimensions));
                tag.Description = ((string?)element.Element("Description") ?? "").Trim();
                var data = element.Elements("Data").ToList();
                if (tag is { IsArray: false, Ref.IsString: true } && data.FirstOrDefault(d => "String" == (string?)d.Attribute("Format")) is { } text)
                {
                    tag.Ref.SetText(StringText.Unquote(text.Value.Trim()));
                }
                else if (data.FirstOrDefault(d => "L5K" == (string?)d.Attribute("Format")) is { } l5k)
                {
                    ReadL5k(tag, l5k.Value);
                }
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException)
            {
                notes.Add($"Tag {name} ({where}) could not be read ({exception.Message}); it is left out.");
            }
        }
    }

    /// <summary>
    /// Reads a value in L5K form: a number for an atomic tag, and [a,b,c] for a structure or an array, one inside another
    /// as the type is. The brackets are not needed to read it, since the type gives the order of the values.
    /// </summary>
    private static void ReadL5k(Tag tag, string text)
    {
        var values = System.Text.RegularExpressions.Regex.Matches(text, @"'(?:\$.|[^'$])*'|[^\[\],\s']+", System.Text.RegularExpressions.RegexOptions.Singleline);
        int next = 0;
        void Read(DataRef place)
        {
            if (next >= values.Count)
            {
                return;
            }
            string value = values[next++].Value;
            if (value.StartsWith('\'') || !Operand.TryParseNumber(value, out double number, out _))
            {
                return;
            }
            if (place.IsReal)
            {
                place.SetReal((float)number);
            }
            else
            {
                place.SetInteger((long)number);
            }
        }
        void ReadAll(DataRef place)
        {
            if (place.IsBit || place.Type is not StructType structure)
            {
                Read(place);
                return;
            }
            foreach (var member in structure.Members.Where(member => member.Bit < 0))
            {
                if (structure.StringSize > 0 && member.Length > 0)
                {
                    // The characters of a string type: 'Hello$00$00', of which .LEN count.
                    if (next < values.Count)
                    {
                        string characters = StringText.Unquote(values[next++].Value);
                        int length = (int)Math.Clamp(place.Member("LEN")!.Value.GetInteger(), 0, characters.Length);
                        place.SetText(characters[..length]);
                    }
                }
                else if (member.Length > 0)
                {
                    for (int i = 0; i < member.Length; ++i)
                    {
                        ReadAll(DataRef.ElementOf(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, i));
                    }
                }
                else
                {
                    ReadAll(place.Member(member));
                }
            }
        }
        for (int i = 0; i < tag.Count; ++i)
        {
            ReadAll(tag.Element(i));
        }
    }

    private static string WriteL5k(Tag tag) => tag.IsArray
        ? $"[{string.Join(',', Enumerable.Range(0, tag.Count).Select(i => WriteL5k(tag.Element(i), true)))}]"
        : WriteL5k(tag.Ref, false);

    private static string WriteL5k(DataRef place, bool isElement)
    {
        if (place.IsBit && isElement)
        {
            return place.GetBool() ? "2#1" : "2#0"; // an element of a BOOL array
        }
        if (place.IsBoolean || place.Type is not StructType structure)
        {
            return place.IsReal ? place.GetReal().ToString("R", CultureInfo.InvariantCulture) : place.GetInteger().ToString(CultureInfo.InvariantCulture);
        }
        if (structure.StringSize > 0)
        {
            string text = place.GetText() ?? "";
            return $"[{text.Length},{StringText.Quote(text.PadRight(structure.StringSize, '\0'))}]";
        }
        return "[" + string.Join(',', structure.Members.Where(member => member.Bit < 0).Select(member => 0 == member.Length
            ? WriteL5k(place.Member(member), false)
            : "[" + string.Join(',', Enumerable.Range(0, member.Length).Select(i =>
                WriteL5k(DataRef.ElementOf(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, i), true))) + "]")) + "]";
    }

    private static XElement WriteDataType(StructType type) => new("DataType",
        new XAttribute("Name", type.Name),
        new XAttribute("Family", type.StringSize > 0 ? "StringFamily" : "NoFamily"),
        new XAttribute("Class", "User"),
        0 == type.Description.Length ? null : new XElement("Description", new XCData(type.Description)),
        new XElement("Members", type.Members.Select(member => new XElement("Member",
            new XAttribute("Name", member.Name),
            new XAttribute("DataType", member.Bit >= 0 ? "BIT" : member.Type.Name),
            new XAttribute("Dimension", member.Length),
            new XAttribute("Radix", member.Type is StructType ? "NullType" : ReferenceEquals(member.Type, AtomicType.Real) ? "Float" : "Decimal"),
            new XAttribute("Hidden", member.Hidden ? "true" : "false"),
            member.Bit < 0 ? null : new XAttribute("Target", type.Members.First(m => m.Bit < 0 && m.Offset == member.Offset).Name),
            member.Bit < 0 ? null : new XAttribute("BitNumber", member.Bit),
            new XAttribute("ExternalAccess", "Read/Write"),
            0 == member.Description.Length ? null : new XElement("Description", new XCData(member.Description))))));

    private static XElement WriteTask(Controller controller, ControllerTask task) => new("Task",
        new XAttribute("Name", task.Name),
        new XAttribute("Type", task.Kind.ToString().ToUpperInvariant()),
        TaskKind.Periodic == task.Kind ? new XAttribute("Rate", task.PeriodMicroseconds / 1000.0) : null,
        new XAttribute("Priority", task.Priority),
        new XAttribute("Watchdog", task.WatchdogMicroseconds / 1000.0),
        new XAttribute("DisableUpdateOutputs", "false"),
        new XAttribute("InhibitTask", task.Inhibited ? "true" : "false"),
        new XElement("ScheduledPrograms", controller.Programs.Where(program => ReferenceEquals(task, controller.TaskOf(program)))
            .Select(program => new XElement("ScheduledProgram", new XAttribute("Name", program.Name)))));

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
            null == controller.FaultHandlerName ? null : new XAttribute("MajorFaultProgram", controller.FaultHandlerName),
            null == controller.PowerUpHandlerName ? null : new XAttribute("PowerLossProgram", controller.PowerUpHandlerName),
            0 == controller.UserTypes.All.Count ? null : new XElement("DataTypes", controller.UserTypes.All.Select(WriteDataType)),
            new XElement("Tags", WriteTags(controller.Tags)),
            new XElement("Programs", controller.Programs.Select(WriteProgram)),
            new XElement("Tasks", controller.Tasks.Select(task => WriteTask(controller, task))));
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
        null == program.FaultRoutineName ? null : new XAttribute("FaultRoutineName", program.FaultRoutineName),
        !program.Disabled ? null : new XAttribute("Disabled", "true"),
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
            tag.IsArray ? new XAttribute("Dimensions", string.Join(' ', tag.Dimensions)) : null,
            string.IsNullOrEmpty(tag.Description) ? null : new XElement("Description", new XCData(tag.Description)),
            new XElement("Data", new XAttribute("Format", "L5K"), new XCData(WriteL5k(tag))),
            tag is { IsArray: false, Ref.IsString: true }
                ? new XElement("Data", new XAttribute("Format", "String"), new XAttribute("Length", (tag.Ref.GetText() ?? "").Length),
                    new XCData(tag.Ref.Format()))
                : null));
}
