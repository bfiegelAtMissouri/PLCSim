// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using System.Xml.Linq;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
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
    /// Reads an L5X project. What PLCSim does not support yet (a data type, a routine in another language) is listed in
    /// <paramref name="warnings"/>, so a lab project still opens with the parts PLCSim can run. It stays in the controller's
    /// copy of the file, and saving the project writes it back.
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
        var file = new SourceFile(content);
        var controller = new Controller(model) { Source = ControllerFamily.Logix == model.Family ? file : null, Name = (string?)controllerElement.Attribute("Name") ?? "Controller" };
        ReadBlocks(controllerElement.Element(BlocksElement), controller, file, notes);
        ReadDataTypes(controllerElement.Element("DataTypes"), controller.UserTypes, file, notes);
        ReadAddOns(controllerElement.Element("AddOnInstructionDefinitions"), controller.UserTypes, file, notes);
        var modules = controllerElement.Element("Modules")?.Elements("Module").Select(module => (string?)module.Attribute("Name") ?? "")
            .Where(name => "Local" != name).ToList() ?? [];
        if (modules.Count > 0)
        {
            notes.Add($"The I/O configuration ({string.Join(", ", modules)}) is kept, but PLCSim runs the lab station's modules with its own settings; rungs "
                + "that use tags of other modules do not verify.");
        }
        controller.FaultHandlerName = NameOf(controllerElement, "MajorFaultProgram");
        controller.PowerUpHandlerName = NameOf(controllerElement, "PowerLossProgram");
        ReadTags(controllerElement.Element("Tags"), controller.Tags, controller.UserTypes, "", file, notes);
        foreach (var programElement in controllerElement.Element("Programs")?.Elements("Program") ?? [])
        {
            var program = new Program((string?)programElement.Attribute("Name") ?? "MainProgram")
            {
                MainRoutineName = (string?)programElement.Attribute("MainRoutineName") ?? "MainRoutine",
                FaultRoutineName = NameOf(programElement, "FaultRoutineName"),
                Disabled = "true" == (string?)programElement.Attribute("Disabled"),
            };
            ReadTags(programElement.Element("Tags"), program.Tags, controller.UserTypes, program.Name, file, notes);
            foreach (var routineElement in programElement.Element("Routines")?.Elements("Routine") ?? [])
            {
                if (ReadRoutine(routineElement, program.Name, file, notes) is { } routine)
                {
                    program.Routines.Add(routine);
                }
            }
            controller.Programs.Add(program);
        }
        ReadTasks(controllerElement.Element("Tasks"), controller, notes);
        if (null != controller.Micro820)
        {
            controller.ResetInstances();
        }
        warnings = notes;
        return controller;
    }

    /// <summary>Reads a ladder or structured text routine, or returns null for one in another language.</summary>
    private static Routine? ReadRoutine(XElement element, string owner, SourceFile file, List<string> notes)
    {
        string name = (string?)element.Attribute("Name") ?? "Routine";
        string type = (string?)element.Attribute("Type") ?? "";
        if ("ST" == type)
        {
            return new Routine(name, RoutineLanguage.StructuredText)
            {
                Text = string.Join("\n", element.Element("STContent")?.Elements("Line").Select(line => line.Value.TrimEnd('\r', '\n')) ?? []),
            };
        }
        if ("FBD" == type && null != element.Element("FBDContent") && BenchRoot == element.Document?.Root?.Name.LocalName)
        {
            return new Routine(name, RoutineLanguage.FunctionBlockDiagram) { Diagram = Micro800.MicroDiagram.FromXml(element.Element("FBDContent")) };
        }
        if ("RLL" != type)
        {
            file.LeftOut.Add(element);
            notes.Add($"{owner}/{name} is a {LanguageName(type)} routine, which PLCSim does not run yet.");
            return null;
        }
        var routine = new Routine(name);
        foreach (var rung in element.Element("RLLContent")?.Elements("Rung") ?? [])
        {
            string text = ((string?)rung.Element("Text") ?? "").Trim();
            string comment = ((string?)rung.Element("Comment") ?? "").Trim();
            try
            {
                routine.Rungs.Add(Rung.Parse(text, comment));
            }
            catch (FormatException exception)
            {
                notes.Add($"{owner}/{name} rung {routine.Rungs.Count} cannot be read: {exception.Message}");
                routine.Rungs.Add(Rung.Unreadable(text, comment, exception.Message));
            }
        }
        return routine;
    }

    /// <summary>Reads the Add-On Instructions. One may use another that stands after it in the file.</summary>
    private static void ReadAddOns(XElement? definitions, UserTypes into, SourceFile file, List<string> notes)
    {
        var waiting = definitions?.Elements().ToList() ?? [];
        while (waiting.Count > 0)
        {
            var problems = new Dictionary<XElement, string>();
            foreach (var element in waiting)
            {
                try
                {
                    into.Add(ReadAddOn(element, into, file));
                }
                catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
                {
                    problems[element] = exception.Message;
                }
            }
            if (problems.Count == waiting.Count)
            {
                foreach (var (element, problem) in problems)
                {
                    file.LeftOut.Add(element);
                    notes.Add($"The Add-On Instruction {(string?)element.Attribute("Name")} cannot be used ({problem}); rungs that use it do not verify.");
                }
                return;
            }
            waiting = [.. problems.Keys];
        }
    }

    private static AddOnDefinition ReadAddOn(XElement element, UserTypes known, SourceFile file)
    {
        if ("AddOnInstructionDefinition" != element.Name.LocalName)
        {
            throw new FormatException("its source is protected");
        }
        var members = new List<AddOnMember>();
        foreach (var member in (element.Element("Parameters")?.Elements() ?? []).Concat(element.Element("LocalTags")?.Elements() ?? []))
        {
            string name = (string?)member.Attribute("Name") ?? "";
            string typeName = (string?)member.Attribute("DataType") ?? "";
            var dimensions = ((string?)member.Attribute("Dimensions") ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            if (dimensions.Length > 1)
            {
                throw new FormatException($"{name} is an array of several dimensions, which PLCSim does not support in an Add-On Instruction");
            }
            members.Add(new AddOnMember(name,
                Enum.TryParse<AddOnUsage>((string?)member.Attribute("Usage"), ignoreCase: true, out var usage) ? usage : AddOnUsage.Local,
                known.Find(typeName) ?? throw new FormatException($"{name} is a {typeName}, a data type PLCSim does not support"),
                dimensions.Length > 0 ? int.Parse(dimensions[0], CultureInfo.InvariantCulture) : 0,
                "true" == (string?)member.Attribute("Required"),
                ((string?)member.Element("Description") ?? "").Trim(),
                (member.Elements("DefaultData").FirstOrDefault(d => "L5K" == (string?)d.Attribute("Format"))?.Value ?? "").Trim(),
                (string?)member.Attribute("AliasFor") ?? ""));
        }
        var definition = new AddOnDefinition((string?)element.Attribute("Name") ?? "", members, ((string?)element.Element("Description") ?? "").Trim())
        {
            RunsPrescan = "true" == (string?)element.Attribute("ExecutePrescan"),
            RunsEnableInFalse = "true" == (string?)element.Attribute("ExecuteEnableInFalse"),
        };
        foreach (var routineElement in element.Element("Routines")?.Elements("Routine") ?? [])
        {
            string type = (string?)routineElement.Attribute("Type") ?? "";
            definition.Body.Routines.Add(type is "RLL" or "ST"
                ? ReadRoutine(routineElement, definition.Name, file, [])!
                : throw new FormatException($"its {(string?)routineElement.Attribute("Name")} routine is a {LanguageName(type)}, which PLCSim does not run yet"));
        }
        return definition;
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
    private static void ReadDataTypes(XElement? types, UserTypes into, SourceFile file, List<string> notes)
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
                file.LeftOut.UnionWith(problems.Keys);
                notes.AddRange(problems.Select(p => $"The data type {(string?)p.Key.Attribute("Name")} cannot be used ({p.Value})."));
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
    /// Reads the tasks, and puts the programs in the order they run. Programs no task schedules do not run.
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
                task.Trigger = (string?)element.Element("EventInfo")?.Attribute("EventTrigger") ?? task.Trigger;
                task.HasTimeout = "true" == (string?)element.Element("EventInfo")?.Attribute("EnableTimeout");
                if (ControllerTask.InstructionTrigger != task.Trigger)
                {
                    notes.Add($"Task {name} is triggered by {task.Trigger}, which does not happen in PLCSim; only an EVENT instruction{(task.HasTimeout ? " or its timeout" : "")} runs it.");
                }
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
        // The programs of a task go in its order, in the places they have among the others, which stay where they are.
        foreach (var inTask in order.GroupBy(program => program.Task))
        {
            var places = inTask.Select(program => controller.Programs.IndexOf(program)).Order().ToList();
            foreach (var (place, program) in places.Zip(inTask.ToList()))
            {
                controller.Programs[place] = program;
            }
        }
    }

    private static long Milliseconds(XElement element, string attribute, long otherwise) =>
        double.TryParse((string?)element.Attribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value > 0
            ? (long)Math.Round(value * 1000)
            : otherwise;

    private static void ReadTags(XElement? tags, TagScope scope, UserTypes types, string program, SourceFile file, List<string> notes)
    {
        string where = 0 == program.Length ? "controller" : $"program {program}";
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
                    file.LeftOut.Add(element);
                    notes.Add($"Tag {name} ({where}) is a {tagType.ToLowerInvariant()} tag, which PLCSim does not support yet.");
                    continue;
                }
                string typeName = (string?)element.Attribute("DataType") ?? "";
                var type = types.Find(typeName);
                if (null == type)
                {
                    file.LeftOut.Add(element);
                    notes.Add($"Tag {name} ({where}) is a {typeName}, a data type PLCSim does not support.");
                    continue;
                }
                var dimensions = ((string?)element.Attribute("Dimensions") ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
                    .Select(d => int.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out int size) ? size
                        : throw new FormatException($"{name} has the dimension {d}, which is not a size PLCSim can hold")).ToArray();
                var tag = scope.Add(new Tag(name, type, dimensions));
                tag.Description = ((string?)element.Element("Description") ?? "").Trim();
                tag.SetInitial((string?)element.Attribute("Initial") ?? "");
                tag.IsRetained = "true" == (string?)element.Attribute("Retained");
                var data = element.Elements("Data").ToList();
                if (tag is { IsArray: false, Ref.IsString: true } && data.FirstOrDefault(d => "String" == (string?)d.Attribute("Format")) is { } text)
                {
                    tag.Ref.SetText(StringText.Unquote(text.Value.Trim()));
                }
                else if (DecoratedData.IsNeededFor(type))
                {
                    var l5kData = data.FirstOrDefault(d => "L5K" == (string?)d.Attribute("Format"));
                    var decorated = data.FirstOrDefault(d => "Decorated" == (string?)d.Attribute("Format"));
                    if (file.ValuesOf(program, name) is { } values)
                    {
                        L5kText.Read(tag, values);
                    }
                    DecoratedData.Read(tag, decorated);
                    if (data.FirstOrDefault(d => AlarmFormat == (string?)d.Attribute("Format")) is { } alarm)
                    {
                        ReadAlarm(tag, alarm);
                        tag.FileData = ([.. tag.Data], data);
                    }
                    else if (null != l5kData)
                    {
                        // The L5K form has the local tags too. It is used only when its parameters agree with the ones the
                        // file gives by name; otherwise the file's data is kept to write back while the tag is unchanged.
                        var all = new Tag(name, type, dimensions);
                        if (DecoratedData.IsLayoutKnown(type) && L5kText.Read(all, l5kData.Value) && (null == decorated || DecoratedData.Agrees(all, tag)))
                        {
                            all.Data.CopyTo(tag.Data, 0);
                        }
                        else
                        {
                            if (DecoratedData.HasLocalTags(type))
                            {
                                notes.Add($"Tag {name} ({where}): the local tags of its Add-On Instruction start at their first values, since PLCSim cannot "
                                    + "tell the order of the values in the file.");
                            }
                            tag.FileData = ([.. tag.Data], data);
                        }
                    }
                }
                else if (data.FirstOrDefault(d => "L5K" == (string?)d.Attribute("Format")) is { } l5k)
                {
                    L5kText.Read(tag, l5k.Value);
                }
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException)
            {
                file.LeftOut.Add(element);
                notes.Add($"Tag {name} ({where}) cannot be used ({exception.Message}).");
            }
        }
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

    private static XElement WriteAddOn(AddOnDefinition definition)
    {
        XElement Member(AddOnMember member) => new(AddOnUsage.Local == member.Usage ? "LocalTag" : "Parameter",
            new XAttribute("Name", member.Name),
            AddOnUsage.Local == member.Usage ? null : new XAttribute("TagType", member.AliasFor.Length > 0 ? "Alias" : "Base"),
            new XAttribute("DataType", member.Type.Name),
            0 == member.Length ? null : new XAttribute("Dimensions", member.Length),
            AddOnUsage.Local == member.Usage ? null : new XAttribute("Usage", member.Usage),
            0 == member.AliasFor.Length ? null : new XAttribute("AliasFor", member.AliasFor),
            member.Type is StructType ? null : new XAttribute("Radix", ReferenceEquals(member.Type, AtomicType.Real) ? "Float" : "Decimal"),
            AddOnUsage.Local == member.Usage ? null : new XAttribute("Required", member.IsArgument ? "true" : "false"),
            AddOnUsage.Local == member.Usage ? null : new XAttribute("Visible", member.IsArgument ? "true" : "false"),
            AddOnUsage.InOut == member.Usage ? null : new XAttribute("ExternalAccess", member.Usage switch
            {
                AddOnUsage.Local => "None",
                AddOnUsage.Output => "Read Only",
                _ => "Read/Write",
            }),
            0 == member.Description.Length ? null : new XElement("Description", new XCData(member.Description)),
            AddOnUsage.InOut == member.Usage || 0 == member.Default.Length ? null
                : new XElement("DefaultData", new XAttribute("Format", "L5K"), new XCData(member.Default)));
        var enables = new[] { "EnableIn", "EnableOut" }.Select(name =>
        {
            var element = Member(new AddOnMember(name, "EnableIn" == name ? AddOnUsage.Input : AddOnUsage.Output, AtomicType.Bool, Required: false));
            element.SetAttributeValue("ExternalAccess", "Read Only");
            return element;
        });
        return new XElement("AddOnInstructionDefinition",
            new XAttribute("Name", definition.Name),
            new XAttribute("Revision", "1.0"),
            new XAttribute("ExecutePrescan", definition.RunsPrescan ? "true" : "false"),
            new XAttribute("ExecutePostscan", "false"),
            new XAttribute("ExecuteEnableInFalse", definition.RunsEnableInFalse ? "true" : "false"),
            0 == definition.Description.Length ? null : new XElement("Description", new XCData(definition.Description)),
            new XElement("Parameters", enables, definition.Members.Where(m => AddOnUsage.Local != m.Usage).Select(Member)),
            new XElement("LocalTags", definition.Members.Where(m => AddOnUsage.Local == m.Usage).Select(Member)),
            new XElement("Routines", definition.Body.Routines.Select(WriteRoutine)));
    }

    private static XElement WriteTask(Controller controller, ControllerTask task) => new("Task",
        new XAttribute("Name", task.Name),
        new XAttribute("Type", task.Kind.ToString().ToUpperInvariant()),
        TaskKind.Continuous != task.Kind ? new XAttribute("Rate", task.PeriodMicroseconds / 1000.0) : null,
        new XAttribute("Priority", task.Priority),
        new XAttribute("Watchdog", task.WatchdogMicroseconds / 1000.0),
        new XAttribute("DisableUpdateOutputs", "false"),
        new XAttribute("InhibitTask", task.Inhibited ? "true" : "false"),
        TaskKind.Event != task.Kind ? null : new XElement("EventInfo", new XAttribute("EventTrigger", task.Trigger),
            new XAttribute("EnableTimeout", task.HasTimeout ? "true" : "false")),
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

    /// <summary>The XML processing instruction that holds a part a student added: its kind, name, and place.</summary>
    private const string PartInstruction = "PLCSim-part";

    /// <summary>The XML processing instruction that holds the program of a Micro820 a student added: its name, and its project
    /// in base 64, since the text of an instruction cannot hold every character.</summary>
    private const string ProgramInstruction = "PLCSim-program";

    private static IEnumerable<string[]> Saved(XDocument document, string instruction) => document.Root!.Nodes().OfType<XProcessingInstruction>()
        .Where(i => instruction == i.Target).Select(i => i.Data.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string Decoded(string text) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(text));

    /// <summary>Puts the parts, their programs, and the patch leads saved in a project on a station. Returns notes about any
    /// that cannot be put back.</summary>
    public static List<string> RestoreStation(string xml, Station.Station station)
    {
        var notes = new List<string>();
        var document = XDocument.Parse(xml);
        foreach (string[] words in Saved(document, PartInstruction))
        {
            if (words.Length is 4 or 5 && Station.PartKind.All.FirstOrDefault(k => k.Key == words[0]) is { } kind && station.IsFree(words[1])
                && double.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(words[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
            {
                try
                {
                    station.AddPart(kind, x, y, words[1]).Part.Settings = 5 == words.Length ? words[4] : "";
                }
                catch (ArgumentException exception)
                {
                    notes.Add($"The part {words[1]} cannot be added: {exception.Message}");
                }
            }
            else
            {
                notes.Add($"A part ({string.Join(' ', words)}) cannot be added.");
            }
        }
        foreach (string[] words in Saved(document, ProgramInstruction).Where(words => 2 == words.Length))
        {
            if (station.Micro820s.FirstOrDefault(p => p.Id == words[0]) is { } micro)
            {
                micro.Load(Load(Decoded(words[1]), out var warnings));
                notes.AddRange(warnings.Select(warning => $"{words[0]}: {warning}"));
            }
        }
        int lost = LoadPatchLeads(xml).Count(lead => !station.TryPatch(lead.From, lead.To));
        if (lost > 0)
        {
            notes.Add($"{lost} patch lead{(1 == lost ? " goes" : "s go")} to jacks this station does not have.");
        }
        return notes;
    }

    /// <summary>True for a saved bench, which has no controller but those among its parts.</summary>
    public static bool IsBench(string xml) => XDocument.Parse(xml).Root is { Name.LocalName: BenchRoot } root && null == root.Element("Controller");

    /// <summary>Reads a program for a Micro820: a saved program, or the first one on a saved bench.</summary>
    public static Controller LoadMicroProgram(string xml, out List<string> warnings)
    {
        string program = IsBench(xml)
            ? Saved(XDocument.Parse(xml), ProgramInstruction).FirstOrDefault(words => 2 == words.Length) is { } first ? Decoded(first[1])
                : throw new FormatException("the bench in it has no controller")
            : xml;
        var controller = Load(program, out warnings);
        return null != controller.Micro820 ? controller : throw new FormatException("it is a project for a Logix controller, which a Micro820 cannot run");
    }

    private const string BenchRoot = "PLCSimProject";

    private const string BlocksElement = "UserDefinedBlocks";

    /// <summary>A Micro800 project's user-defined functions and function blocks.</summary>
    private static XElement WriteBlocks(IEnumerable<Micro800.MicroBlockDefinition> blocks) => new(BlocksElement, blocks.Select(block => new XElement("Block",
        new XAttribute("Name", block.Name),
        new XAttribute("Kind", block.IsFunction ? "Function" : "FunctionBlock"),
        0 == block.Description.Length ? null : new XElement("Description", new XCData(block.Description)),
        block.Members.Select(member => new XElement("Variable",
            new XAttribute("Name", member.Name),
            new XAttribute("Usage", member.Usage),
            new XAttribute("DataType", member.Type.Name),
            0 == member.Length ? null : new XAttribute("Dimensions", member.Length),
            0 == member.Initial.Length ? null : new XAttribute("Initial", member.Initial),
            0 == member.Description.Length ? null : new XElement("Description", new XCData(member.Description)))),
        WriteRoutine(block.Routine))));

    private static void ReadBlocks(XElement? blocks, Controller controller, SourceFile file, List<string> notes)
    {
        foreach (var element in null == controller.Micro820 ? [] : blocks?.Elements("Block") ?? [])
        {
            string name = (string?)element.Attribute("Name") ?? "";
            try
            {
                var members = element.Elements("Variable").Select(v => new Micro800.MicroMember((string?)v.Attribute("Name") ?? "",
                    Enum.Parse<Micro800.MicroUsage>((string?)v.Attribute("Usage") ?? "Local"),
                    controller.UserTypes.Find((string?)v.Attribute("DataType") ?? "") ?? throw new FormatException($"{(string?)v.Attribute("DataType")} is not a data type"),
                    (int?)v.Attribute("Dimensions") ?? 0, (string?)v.Attribute("Initial") ?? "", ((string?)v.Element("Description") ?? "").Trim())).ToList();
                var body = ReadRoutine(element.Element("Routine") ?? throw new FormatException("it has no body"), name, file, notes)!;
                Micro800.MicroBlockDefinition.Set(controller, new Micro800.MicroBlockDefinition(name, "Function" == (string?)element.Attribute("Kind"), members, body,
                    ((string?)element.Element("Description") ?? "").Trim()));
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
            {
                notes.Add($"The user-defined block {name} cannot be used ({exception.Message}).");
            }
        }
    }

    /// <summary>The station's parts, programs, and patch leads.</summary>
    private static IEnumerable<XProcessingInstruction> WriteStation(Station.Station station) =>
        station.Added.Select(added => new XProcessingInstruction(PartInstruction,
                string.Create(CultureInfo.InvariantCulture, $"{added.Kind.Key} {added.Part.Id} {added.X:0} {added.Y:0} {added.Part.Settings}").TrimEnd()))
            .Concat(station.Micro820s.Select(micro => new XProcessingInstruction(ProgramInstruction,
                $"{micro.Id} {Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Save(micro.Controller)))}")))
            .Concat(station.PatchLeads.Select(lead => new XProcessingInstruction(LeadInstruction, $"{lead.From} {lead.To}")));

    /// <summary>Writes a bench that has no Logix controller: its parts, their programs, and its leads.</summary>
    public static string SaveBench(Station.Station station) =>
        new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), new XElement(BenchRoot, WriteStation(station))).ToString();

    /// <summary>Writes the project as L5X, with the station's patch leads when a station is given. A Micro800 project has the
    /// same form inside, but is not an L5X file: its root says so.</summary>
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
            0 == controller.UserTypes.AddOns.Count ? null
                : new XElement("AddOnInstructionDefinitions", controller.UserTypes.AddOns.Select(WriteAddOn)),
            new XElement("Tags", WriteTags(controller.Tags)),
            new XElement("Programs", controller.Programs.Select(WriteProgram)),
            new XElement("Tasks", controller.Tasks.Select(task => WriteTask(controller, task))));
        bool logix = null == controller.Micro820;
        if (!logix)
        {
            controllerElement.SetAttributeValue("MajorRev", null);
            controllerElement.SetAttributeValue("MinorRev", null);
            if (controller.UserTypes.Blocks.Count > 0)
            {
                controllerElement.AddFirst(WriteBlocks(controller.UserTypes.Blocks));
            }
        }
        var root = new XElement(logix ? "RSLogix5000Content" : BenchRoot,
            logix ? new XAttribute("SchemaRevision", "1.0") : null,
            logix ? new XAttribute("SoftwareRevision", "38.03") : null,
            new XAttribute("TargetName", controller.Name),
            new XAttribute("TargetType", "Controller"),
            new XAttribute("ContainsContext", "false"),
            null == station ? null : WriteStation(station),
            WriteValues("", controller.Tags),
            controller.Programs.Select(program => WriteValues(program.Name, program.Tags)),
            controllerElement);
        controller.Source?.AddTo(root);
        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).ToString();
    }

    private static IEnumerable<XProcessingInstruction> WriteValues(string program, TagScope scope) => scope.Tags
        .Where(tag => Tag.IsValidName(tag.Name) && DecoratedData.IsNeededFor(tag.Type) && !DecoratedData.IsLayoutKnown(tag.Type)).Select(tag => SourceFile.WriteValues(program, tag));

    private static XElement WriteProgram(Program program) => new("Program",
        new XAttribute("Name", program.Name),
        new XAttribute("MainRoutineName", program.MainRoutineName),
        null == program.FaultRoutineName ? null : new XAttribute("FaultRoutineName", program.FaultRoutineName),
        !program.Disabled ? null : new XAttribute("Disabled", "true"),
        new XElement("Tags", WriteTags(program.Tags)),
        new XElement("Routines", program.Routines.Select(WriteRoutine)));

    /// <summary>The form Studio 5000 gives an alarm tag's settings in: attributes named for the parameters.</summary>
    private const string AlarmFormat = "Alarm";

    private static void ReadAlarm(Tag tag, XElement alarm)
    {
        foreach (var attribute in alarm.Elements().FirstOrDefault()?.Attributes() ?? [])
        {
            if (tag.Ref.Member(attribute.Name.LocalName) is { } place && !ReferenceEquals(place.Type, AtomicType.Lint))
            {
                place.SetFromText(attribute.Value switch { "true" => "1", "false" => "0", var other => other });
            }
        }
    }

    /// <summary>A file's own alarm data, with the settings as they are now.</summary>
    private static XElement WriteAlarm(Tag tag, XElement original)
    {
        var alarm = new XElement(original);
        foreach (var attribute in alarm.Elements().FirstOrDefault()?.Attributes() ?? [])
        {
            if (tag.Ref.Member(attribute.Name.LocalName) is { } place && !ReferenceEquals(place.Type, AtomicType.Lint))
            {
                attribute.Value = place.IsBoolean ? (place.GetBool() ? "true" : "false") : place.IsReal ? place.GetReal().ToString("R", CultureInfo.InvariantCulture) : place.Format();
            }
        }
        return alarm;
    }

    private static XElement WriteRoutine(Routine routine) => new("Routine",
        new XAttribute("Name", routine.Name),
        new XAttribute("Type", routine.Language switch { RoutineLanguage.StructuredText => "ST", RoutineLanguage.FunctionBlockDiagram => "FBD", _ => "RLL" }),
        RoutineLanguage.FunctionBlockDiagram != routine.Language ? null : routine.Diagram.ToXml(),
        RoutineLanguage.StructuredText != routine.Language ? null : new XElement("STContent", routine.Text.ReplaceLineEndings("\n").Split('\n')
            .Select((line, i) => new XElement("Line", new XAttribute("Number", i), new XCData(line)))),
        RoutineLanguage.Ladder != routine.Language ? null : new XElement("RLLContent", routine.Rungs.Select((rung, i) => new XElement("Rung",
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
        .Where(tag => !scope.IsSystem(tag))
        .Select(tag => new XElement("Tag",
            new XAttribute("Name", tag.Name),
            new XAttribute("TagType", "Base"),
            new XAttribute("DataType", tag.Type.Name),
            0 == tag.Initial.Length ? null : new XAttribute("Initial", tag.Initial),
            tag.IsRetained ? new XAttribute("Retained", "true") : null,
            tag.IsArray ? new XAttribute("Dimensions", string.Join(' ', tag.Dimensions)) : null,
            string.IsNullOrEmpty(tag.Description) ? null : new XElement("Description", new XCData(tag.Description)),
            DecoratedData.IsNeededFor(tag.Type)
                ? tag.FileData is { } file && file.Read.AsSpan().SequenceEqual(tag.Data) ? file.Data.Select(data => new XElement(data))
                    : tag.FileData?.Data.FirstOrDefault(d => AlarmFormat == (string?)d.Attribute("Format")) is { } alarm ? WriteAlarm(tag, alarm)
                    : DecoratedData.IsLayoutKnown(tag.Type)
                        ? new[] { new XElement("Data", new XAttribute("Format", "L5K"), new XCData(L5kText.Write(tag))), DecoratedData.Write(tag) }
                        : DecoratedData.Write(tag)
                : new XElement("Data", new XAttribute("Format", "L5K"), new XCData(L5kText.Write(tag))),
            tag is { IsArray: false, Ref.IsString: true }
                ? new XElement("Data", new XAttribute("Format", "String"), new XAttribute("Length", (tag.Ref.GetText() ?? "").Length),
                    new XCData(tag.Ref.Format()))
                : null));
}
