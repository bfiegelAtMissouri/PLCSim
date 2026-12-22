// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// The structures of the alarm instructions, ALARM_DIGITAL and ALARM_ANALOG, with the parameters 1756-RM018 lists. Their
/// layout and hidden members are PLCSim's (GAPS.md).
/// </summary>
public static class AlarmTypes
{
    /// <summary>The conditions of an analog alarm, by the prefix of their parameters.</summary>
    internal static readonly string[] Levels = ["HH", "H", "L", "LL"], Rates = ["ROCPos", "ROCNeg"], Conditions = [.. Levels, .. Rates];

    private static readonly DataType Flag = AtomicType.Bool, Whole = AtomicType.Dint, Real = AtomicType.Real, Stamp = AtomicType.Lint;

    /// <summary>Lays out a structure: the BOOLs in DINTs, and then the others, the 8-byte ones first.</summary>
    internal static StructType Layout(string name, IEnumerable<(string Name, DataType Type, bool Hidden)> members, Action<DataRef> defaults)
    {
        var all = members.ToList();
        var placed = new Dictionary<string, Member>();
        int offset = 0;
        foreach (var (member, type, hidden) in all.Where(m => !ReferenceEquals(m.Type, Flag)).OrderByDescending(m => m.Type.Size))
        {
            placed[member] = new Member(member, type, offset, Hidden: hidden);
            offset += type.Size;
        }
        var words = new List<Member>();
        int bits = 0;
        foreach (var (member, _, hidden) in all.Where(m => ReferenceEquals(m.Type, Flag)))
        {
            if (0 == bits % 32)
            {
                words.Add(new Member($"Bits{words.Count}", Whole, offset + 4 * words.Count, Hidden: true));
            }
            placed[member] = new Member(member, Flag, words[^1].Offset, bits++ % 32, hidden);
        }
        offset += 4 * words.Count;
        return new StructType(name, (offset + 7) / 8 * 8, [.. words, .. all.Select(m => placed[m.Name])], defaults) { WritesMembers = true, HasKnownLayout = false };
    }

    private static IEnumerable<(string, DataType, bool)> Make(DataType type, bool hidden, params IEnumerable<string> names) => names.Select(name => (name, type, hidden));

    private static IEnumerable<string> Each(string suffix) => Conditions.Select(condition => condition + suffix);

    private static void Set(DataRef tag, params IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            tag.Member(name)!.Value.SetBool(true);
        }
    }

    public static readonly StructType Digital = Layout("ALARM_DIGITAL",
    [
        .. Make(Flag, false, "EnableIn", "In", "InFault", "Condition", "AckRequired", "Latched", "ProgAck", "OperAck", "ProgReset", "OperReset", "ProgSuppress",
            "OperSuppress", "ProgUnsuppress", "OperUnsuppress", "OperShelve", "ProgUnshelve", "OperUnshelve", "ProgDisable", "OperDisable", "ProgEnable", "OperEnable",
            "AlarmCountReset", "UseProgTime"),
        .. Make(Stamp, false, "ProgTime"), .. Make(Whole, false, "Severity", "MinDurationPRE", "ShelveDuration", "MaxShelveDuration"),
        .. Make(Flag, false, "EnableOut", "InAlarm", "Acked", "InAlarmUnack", "Suppressed", "Shelved", "Disabled", "Commissioned"),
        .. Make(Whole, false, "MinDurationACC", "AlarmCount"),
        .. Make(Stamp, false, "InAlarmTime", "AckTime", "RetToNormalTime", "AlarmCountResetTime", "ShelveTime", "UnshelveTime"),
        .. Make(Whole, false, "Status"),
        .. Make(Flag, true, "LastAck", "LastReset", "LastShelve", "Timing", "Reactivated"), .. Make(Stamp, true, "Since", "SinceStamp"),
    ], tag =>
    {
        Set(tag, "EnableIn", "Condition", "AckRequired", "Acked", "Commissioned");
        tag.Member("Severity")!.Value.SetInteger(500);
    });

    public static readonly StructType Analog = Layout("ALARM_ANALOG",
    [
        .. Make(Flag, false, "EnableIn"), .. Make(Real, false, "In"), .. Make(Flag, false, "InFault"), .. Make(Flag, false, Levels.Select(level => level + "Enabled")),
        .. Make(Flag, false, "AckRequired", "ProgAckAll", "OperAckAll"), .. Make(Flag, false, Conditions.SelectMany(c => new[] { c + "ProgAck", c + "OperAck" })),
        .. Make(Flag, false, "ProgSuppress", "OperSuppress", "ProgUnsuppress", "OperUnsuppress"), .. Make(Flag, false, Each("OperShelve")), .. Make(Flag, false, "ProgUnshelveAll"),
        .. Make(Flag, false, Each("OperUnshelve")), .. Make(Flag, false, "ProgDisable", "OperDisable", "ProgEnable", "OperEnable", "AlarmCountReset"),
        .. Make(Flag, false, Levels.Select(level => level + "MinDurationEnable")),
        .. Levels.SelectMany(level => new[] { (level + "Limit", Real, false), (level + "Severity", Whole, false) }),
        .. Make(Whole, false, "MinDurationPRE", "ShelveDuration", "MaxShelveDuration"), .. Make(Real, false, "Deadband"),
        .. Rates.SelectMany(rate => new[] { (rate + "Limit", Real, false), (rate + "Severity", Whole, false) }), .. Make(Real, false, "ROCPeriod"),
        .. Make(Flag, false, "EnableOut", "InAlarm", "AnyInAlarmUnack"), .. Make(Flag, false, Each("InAlarm")), .. Make(Real, false, "ROC"), .. Make(Flag, false, Each("Acked")),
        .. Make(Flag, false, Each("InAlarmUnack")), .. Make(Flag, false, "Suppressed"), .. Make(Flag, false, Each("Shelved")), .. Make(Flag, false, "Disabled", "Commissioned"),
        .. Make(Whole, false, "MinDurationACC"), .. Conditions.SelectMany(c => new[] { (c + "InAlarmTime", Stamp, false), (c + "AlarmCount", Whole, false) }),
        .. Make(Stamp, false, "AckTime", "RetToNormalTime", "AlarmCountResetTime", "ShelveTime", "UnshelveTime"), .. Make(Whole, false, "Status"),
        .. Make(Flag, true, "LastAckAll", "HighTiming", "LowTiming", "Sampled"), .. Make(Flag, true, Conditions.SelectMany(c => new[] { c + "LastAck", c + "LastShelve", c + "Reactivated" })),
        .. Make(Stamp, true, "HighSince", "LowSince", "HighStamp", "LowStamp", "SampledAt"), .. Make(Real, true, "Sample"),
    ], tag =>
    {
        Set(tag, ["EnableIn", "AckRequired", "Commissioned", .. Levels.SelectMany(level => new[] { level + "Enabled", level + "MinDurationEnable" }), .. Each("Acked")]);
        foreach (string condition in Conditions)
        {
            tag.Member(condition + "Severity")!.Value.SetInteger(500);
        }
    });
}

/// <summary>What ALMD and ALMA share: how one alarm condition is acknowledged, counted, shelved, and timed.</summary>
public abstract class AlarmInstruction : Instruction
{
    public override bool IsOutput => true;

    /// <summary>One alarm condition, whose parameters start with a prefix (HH for an analog alarm, none for a digital
    /// one).</summary>
    protected readonly struct Alarm(DataRef tag, string prefix)
    {
        public bool this[string name]
        {
            get => tag.Member(prefix + name)!.Value.GetBool();
            set => tag.Member(prefix + name)!.Value.SetBool(value);
        }

        public long Get(string name) => tag.Member(prefix + name)!.Value.GetInteger();

        public void Set(string name, long value) => tag.Member(prefix + name)!.Value.SetInteger(value);

        public float Real(string name) => tag.Member(prefix + name)!.Value.GetReal();

        public void Real(string name, float value) => tag.Member(prefix + name)!.Value.SetReal(value);

        /// <summary>An operator's request, which the instruction clears as it reads it.</summary>
        public bool Take(string name)
        {
            bool asked = this[name];
            this[name] = false;
            return asked;
        }

        /// <summary>True when a parameter has gone from false to true since the last time.</summary>
        public bool Rises(string name, string last, bool clear = false)
        {
            bool now = this[name];
            bool rises = now && !this[last];
            this[last] = now;
            this[name] = now && !clear;
            return rises;
        }
    }

    /// <summary>The disabled and suppressed states. Enable wins over disable, and unsuppress over suppress.</summary>
    protected static void ReadCommands(Alarm all)
    {
        bool disable = all["ProgDisable"] | all.Take("OperDisable");
        bool enable = all["ProgEnable"] | all.Take("OperEnable");
        all["Disabled"] = !enable && (disable || all["Disabled"]);
        bool suppress = all["ProgSuppress"] | all.Take("OperSuppress");
        bool release = all["ProgUnsuppress"] | all.Take("OperUnsuppress");
        all["Suppressed"] = !release && (suppress || all["Suppressed"]);
    }

    /// <summary>How long a shelved alarm stays shelved, in microseconds: at least a minute, and at most the maximum when there
    /// is one.</summary>
    protected static long ShelveTime(Alarm all)
    {
        long minutes = Math.Max(1, all.Get("ShelveDuration"));
        long most = all.Get("MaxShelveDuration");
        return 60_000_000L * (most > 0 ? Math.Min(minutes, Math.Max(1, most)) : minutes);
    }

    /// <summary>The condition comes on. A shelved one stays acknowledged until it is unshelved.</summary>
    protected static void Activate(Alarm all, Alarm alarm, long detected)
    {
        alarm["InAlarm"] = true;
        alarm["Reactivated"] = alarm["Shelved"];
        alarm["Acked"] = !all["AckRequired"] || (alarm["Shelved"] && alarm["Acked"]);
        alarm.Set("AlarmCount", Math.Min(int.MaxValue, alarm.Get("AlarmCount") + 1));
        alarm.Set("InAlarmTime", detected);
        if (!all["AckRequired"])
        {
            all.Set("AckTime", detected);
        }
    }

    protected static void Unshelve(Alarm all, Alarm alarm)
    {
        if (alarm["Shelved"] && alarm["Reactivated"] && alarm["InAlarm"] && all["AckRequired"])
        {
            alarm["Acked"] = false;
        }
        alarm["Shelved"] = false;
        alarm["Reactivated"] = false;
    }

    protected static void Acknowledge(Alarm all, Alarm alarm, bool asked, long now)
    {
        if (!all["AckRequired"])
        {
            alarm["Acked"] = true;
        }
        else if (asked && !alarm["Acked"])
        {
            alarm["Acked"] = true;
            alarm["Reactivated"] = false;
            all.Set("AckTime", now);
        }
    }

    /// <summary>Sets Status bit 0 when any other bit of it is set.</summary>
    protected static void SetStatus(Alarm all, long faults) => all.Set("Status", 0 == faults ? 0 : faults | 1);

    protected static bool BadSeverity(Alarm alarm) => alarm.Get("Severity") is < 1 or > 1000;
}

/// <summary>
/// ALMD: a digital alarm (1756-RM018). The alarm comes on when In has been equal to Condition for MinDurationPRE. One that is
/// not latched goes off when In changes back; a latched one also needs a reset. On a rung, In is the rung. Structured text gives
/// In as an operand, ALMD(Tag, In, ProgAck, ProgReset, ProgDisable, ProgEnable).
/// </summary>
public sealed class DigitalAlarm : AlarmInstruction
{
    private const int TextOperands = 6;

    public override string Mnemonic => "ALMD";
    public override string Title => "Digital Alarm";
    public override StructType StructureType => AlarmTypes.Digital;
    public override OperandKind[] Operands { get; } = [OperandKind.Structure, .. Enumerable.Repeat(OperandKind.BitSource, 4), OperandKind.Immediate, OperandKind.Immediate];
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (0, [(5, "MinDurationPRE"), (6, "MinDurationACC")]);
    public override string[] OperandLabels => ["ALMD", "ProgAck", "ProgReset", "ProgDisable", "ProgEnable", "MinDurationPRE", "MinDurationACC"];

    public override OperandKind[] OperandsFor(IReadOnlyList<string> texts) =>
        TextOperands == texts.Count ? [OperandKind.Structure, .. Enumerable.Repeat(OperandKind.BitSource, TextOperands - 1)] : Operands;

    public override string? CheckForm(int operands, bool inStructuredText) => inStructuredText == (TextOperands == operands) ? null
        : inStructuredText ? "ALMD in structured text is ALMD(Tag, In, ProgAck, ProgReset, ProgDisable, ProgEnable)."
        : "ALMD on a rung takes 7 operands: the tag, ProgAck, ProgReset, ProgDisable, ProgEnable, MinDurationPRE, and MinDurationACC.";

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var alarm = new Alarm(context.Resolve(element.Operands[0]), "");
        foreach (string name in new[] { "EnableOut", "InAlarm", "InAlarmUnack", "Shelved", "OperAck", "OperReset", "OperSuppress", "OperUnsuppress", "OperShelve", "OperUnshelve",
            "OperDisable", "OperEnable", "Timing", "Reactivated" })
        {
            alarm[name] = false;
        }
        alarm["Acked"] = true;
        alarm["LastAck"] = alarm["LastReset"] = alarm["LastShelve"] = true;
        foreach (string name in new[] { "InAlarmTime", "AckTime", "RetToNormalTime", "AlarmCountResetTime", "ShelveTime", "UnshelveTime" })
        {
            alarm.Set(name, 0);
        }
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var a = new Alarm(context.Resolve(element.Operands[0]), "");
        bool fromText = TextOperands == element.Operands.Length;
        bool Given(int operand) => 0 != context.GetNumber(element.Operands[operand]).Integer;
        a["EnableIn"] = rungIn;
        a["EnableOut"] = rungIn;
        a["In"] = fromText ? Given(1) : rungIn;
        int first = fromText ? 2 : 1;
        (a["ProgAck"], a["ProgReset"], a["ProgDisable"], a["ProgEnable"]) = (Given(first), Given(first + 1), Given(first + 2), Given(first + 3));

        long now = a["UseProgTime"] ? a.Get("ProgTime") : context.Controller.WallClock;
        a.Set("MinDurationACC", 0);
        a["Commissioned"] = true;
        SetStatus(a, (a["InFault"] ? 2 : 0) | (BadSeverity(a) ? 4 : 0));
        ReadCommands(a);
        if (a.Take("AlarmCountReset"))
        {
            a.Set("AlarmCount", 0);
            a.Set("AlarmCountResetTime", now);
        }

        bool shelve = a.Rises("OperShelve", "LastShelve", clear: true);
        bool unshelve = a["ProgUnshelve"] | a.Take("OperUnshelve");
        if (unshelve && a["Shelved"])
        {
            Unshelve(a, a);
            a.Set("UnshelveTime", now);
        }
        else if (shelve && !unshelve)
        {
            a["Shelved"] = true;
            a.Set("ShelveTime", now);
            a.Set("UnshelveTime", now + ShelveTime(a));
        }
        else if (a["Shelved"] && now >= a.Get("UnshelveTime"))
        {
            Unshelve(a, a);
        }

        bool acknowledge = a.Rises("ProgAck", "LastAck") | a.Take("OperAck");
        bool reset = a.Rises("ProgReset", "LastReset") | a.Take("OperReset");
        if (a["Disabled"])
        {
            a["InAlarm"] = a["InAlarmUnack"] = a["Timing"] = false;
            a["Acked"] = true;
            return rungIn;
        }
        if (a["In"] == a["Condition"])
        {
            if (!a["Timing"])
            {
                a["Timing"] = true;
                a.Set("Since", context.Now);
                a.Set("SinceStamp", now);
            }
            if (!a["InAlarm"] && context.Now - a.Get("Since") >= 1000 * a.Get("MinDurationPRE"))
            {
                Activate(a, a, a.Get("SinceStamp"));
            }
        }
        else
        {
            a["Timing"] = false;
            if (a["InAlarm"] && (!a["Latched"] || reset))
            {
                a["InAlarm"] = false;
                a["Acked"] |= a["Latched"]; // a reset also acknowledges
                a.Set("RetToNormalTime", now);
            }
        }
        Acknowledge(a, a, acknowledge, now);
        a["InAlarmUnack"] = a["InAlarm"] && !a["Acked"];
        return rungIn;
    }
}

/// <summary>
/// ALMA: an analog alarm with four levels and two rates of change (1756-RM018). A level comes on when In reaches its limit, after
/// MinDurationPRE for the first one passed in that direction, and goes off past the limit by the Deadband. The rate of change is
/// worked out once in each ROCPeriod.
/// </summary>
public sealed class AnalogAlarm : AlarmInstruction
{
    public override string Mnemonic => "ALMA";
    public override string Title => "Analog Alarm";
    public override StructType StructureType => AlarmTypes.Analog;
    public override OperandKind[] Operands { get; } = [OperandKind.Structure, OperandKind.Source, OperandKind.BitSource, OperandKind.BitSource, OperandKind.BitSource];
    public override string[] OperandLabels => ["ALMA", "In", "ProgAckAll", "ProgDisable", "ProgEnable"];

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var tag = context.Resolve(element.Operands[0]);
        var all = new Alarm(tag, "");
        foreach (string name in new[] { "EnableOut", "InAlarm", "AnyInAlarmUnack", "OperAckAll", "OperSuppress", "OperUnsuppress", "OperDisable", "OperEnable", "HighTiming", "LowTiming", "Sampled" })
        {
            all[name] = false;
        }
        all["LastAckAll"] = true;
        all.Real("ROC", 0);
        foreach (string name in new[] { "AckTime", "RetToNormalTime", "AlarmCountResetTime", "ShelveTime", "UnshelveTime" })
        {
            all.Set(name, 0);
        }
        foreach (string condition in AlarmTypes.Conditions)
        {
            var one = new Alarm(tag, condition);
            foreach (string name in new[] { "InAlarm", "InAlarmUnack", "Shelved", "OperAck", "OperShelve", "OperUnshelve", "Reactivated" })
            {
                one[name] = false;
            }
            one["Acked"] = one["LastAck"] = one["LastShelve"] = true;
            one.Set("InAlarmTime", 0);
        }
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var tag = context.Resolve(element.Operands[0]);
        var all = new Alarm(tag, "");
        all["EnableIn"] = rungIn;
        all["EnableOut"] = rungIn;
        if (!rungIn)
        {
            return false;
        }
        bool Given(int operand) => 0 != context.GetNumber(element.Operands[operand]).Integer;
        float value = (float)context.GetNumber(element.Operands[1]).AsReal;
        all.Real("In", value);
        (all["ProgAckAll"], all["ProgDisable"], all["ProgEnable"]) = (Given(2), Given(3), Given(4));
        var conditions = AlarmTypes.Conditions.ToDictionary(name => name, name => new Alarm(tag, name));
        long now = context.Controller.WallClock;
        all.Set("MinDurationACC", 0);
        all["Commissioned"] = true;
        ReadCommands(all);
        if (all.Take("AlarmCountReset"))
        {
            all.Set("AlarmCountResetTime", now);
            foreach (var one in conditions.Values)
            {
                one.Set("AlarmCount", 0);
            }
        }
        Shelve(all, conditions.Values, now);
        long faults = (all["InFault"] ? 2 : 0) | (conditions.Values.Any(BadSeverity) ? 4 : 0) | (float.IsFinite(value) ? 0 : 0x100);
        var wanted = conditions.Keys.ToDictionary(name => name, _ => false);
        var detected = conditions.Keys.ToDictionary(name => name, _ => now);
        faults |= ReadLevels(context, all, conditions, value, now, wanted, detected);
        faults |= ReadRates(context, all, conditions, value, wanted);
        SetStatus(all, faults);

        bool acknowledgeAll = all.Rises("ProgAckAll", "LastAckAll") | all.Take("OperAckAll");
        foreach (var (name, one) in conditions)
        {
            bool acknowledge = one.Rises("ProgAck", "LastAck") | one.Take("OperAck") | acknowledgeAll;
            if (all["Disabled"])
            {
                one["InAlarm"] = one["InAlarmUnack"] = false;
                one["Acked"] = true;
                continue;
            }
            if (wanted[name] && !one["InAlarm"])
            {
                Activate(all, one, detected[name]);
            }
            else if (!wanted[name] && one["InAlarm"])
            {
                one["InAlarm"] = false;
                all.Set("RetToNormalTime", now);
            }
            Acknowledge(all, one, acknowledge, now);
            one["InAlarmUnack"] = one["InAlarm"] && !one["Acked"];
        }
        all["InAlarm"] = conditions.Values.Any(one => one["InAlarm"]);
        all["AnyInAlarmUnack"] = conditions.Values.Any(one => one["InAlarmUnack"]);
        return true;
    }

    private static void Shelve(Alarm all, ICollection<Alarm> conditions, long now)
    {
        bool expired = conditions.Any(one => one["Shelved"]) && now >= all.Get("UnshelveTime");
        foreach (var one in conditions)
        {
            bool shelve = one.Rises("OperShelve", "LastShelve", clear: true);
            bool unshelve = one.Take("OperUnshelve") | all["ProgUnshelveAll"];
            if (one["Shelved"] && (unshelve || (expired && !shelve)))
            {
                Unshelve(all, one);
                if (unshelve && !conditions.Any(other => other["Shelved"]))
                {
                    all.Set("UnshelveTime", now);
                }
            }
            else if (shelve && !unshelve)
            {
                if (!conditions.Any(other => other["Shelved"]))
                {
                    all.Set("UnshelveTime", now + ShelveTime(all));
                }
                one["Shelved"] = true;
                all.Set("ShelveTime", now);
            }
        }
    }

    /// <summary>Which levels are to be in alarm. Limits that are not in order take every level out of alarm.</summary>
    private static long ReadLevels(ScanContext context, Alarm all, Dictionary<string, Alarm> conditions, float value, long now, Dictionary<string, bool> wanted,
        Dictionary<string, long> detected)
    {
        var enabled = AlarmTypes.Levels.Where(level => conditions[level]["Enabled"]).ToList();
        if (enabled.Zip(enabled.Skip(1)).Any(pair => conditions[pair.First].Real("Limit") <= conditions[pair.Second].Real("Limit")))
        {
            all["HighTiming"] = all["LowTiming"] = false;
            return 8;
        }
        string? high = enabled.LastOrDefault(level => level.StartsWith('H'));
        string? low = enabled.FirstOrDefault(level => level.StartsWith('L'));
        float deadband = all.Real("Deadband");
        bool badDeadband = !(deadband >= 0) || (null != high && null != low && deadband >= conditions[high].Real("Limit") - conditions[low].Real("Limit"));
        deadband = badDeadband ? 0 : deadband;
        foreach (bool above in new[] { true, false })
        {
            string side = above ? "High" : "Low";
            var levels = enabled.Where(level => above == level.StartsWith('H')).ToList();
            bool Past(string level) => above ? value >= conditions[level].Real("Limit") : value <= conditions[level].Real("Limit");
            if (!levels.Any(Past))
            {
                all[side + "Timing"] = false;
            }
            else if (!all[side + "Timing"])
            {
                all[side + "Timing"] = true;
                all.Set(side + "Since", context.Now);
                all.Set(side + "Stamp", now);
            }
            bool waited = all[side + "Timing"] && context.Now - all.Get(side + "Since") >= 1000 * all.Get("MinDurationPRE");
            bool already = levels.Any(level => conditions[level]["InAlarm"]);
            foreach (string level in levels)
            {
                var one = conditions[level];
                float limit = one.Real("Limit");
                bool back = above ? value < limit - deadband : value > limit + deadband;
                wanted[level] = one["InAlarm"] ? !back : Past(level) && (waited || already || !one["MinDurationEnable"]);
                detected[level] = already ? now : all.Get(side + "Stamp");
            }
        }
        return badDeadband ? 16 : 0;
    }

    private static long ReadRates(ScanContext context, Alarm all, Dictionary<string, Alarm> conditions, float value, Dictionary<string, bool> wanted)
    {
        float period = all.Real("ROCPeriod");
        float up = conditions["ROCPos"].Real("Limit");
        float down = conditions["ROCNeg"].Real("Limit");
        long faults = (up >= 0 ? 0 : 0x20) | (down >= 0 ? 0 : 0x40) | (period is >= 0 and <= 32767 ? 0 : 0x80);
        if (!(period > 0) || period > 32767)
        {
            all["Sampled"] = false;
            all.Real("ROC", 0);
            return faults;
        }
        if (!all["Sampled"] || context.Now - all.Get("SampledAt") >= (long)Math.Round(period * 1e6))
        {
            if (all["Sampled"])
            {
                all.Real("ROC", (value - all.Real("Sample")) / period);
            }
            all["Sampled"] = true;
            all.Real("Sample", value);
            all.Set("SampledAt", context.Now);
        }
        float rate = all.Real("ROC");
        wanted["ROCPos"] = up > 0 && rate >= up;
        wanted["ROCNeg"] = down > 0 && rate <= -down;
        return faults;
    }
}
