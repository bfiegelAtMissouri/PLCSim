// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Ladder;

/// <summary>
/// Pending edits to a routine while the controller is in Run. The edits are made to a copy of the routine's rungs, and
/// the controller goes on running the original ones until the edits are finalized, as Studio 5000's pending edits work
/// (PLCSim goes from pending to finalized in one step, without Studio 5000's separate accept, test, and assemble; see
/// GAPS.md).
/// </summary>
public sealed class OnlineEdit
{
    public OnlineEdit(Routine routine)
    {
        Original = routine;
        Pending = new Routine(routine.Name, routine.Language) { Text = routine.Text, IsPending = true };
        Pending.Diagram.CopyFrom(Micro800.MicroDiagram.FromXml(routine.Diagram.ToXml()));
        Pending.Rungs.AddRange(routine.Rungs.Select(rung => Rung.Parse(rung.Text, rung.Comment)));
    }

    /// <summary>The routine the controller runs.</summary>
    public Routine Original { get; }

    /// <summary>The copy being edited.</summary>
    public Routine Pending { get; }

    /// <summary>The pending rungs that are not in the running routine: new ones, and ones changed.</summary>
    public HashSet<Rung> ChangedRungs()
    {
        var match = Match();
        return [.. Pending.Rungs.Where(rung => !match.ContainsKey(rung))];
    }

    /// <summary>
    /// Verifies the edits and puts them in the running routine between two scans. A rung whose text did not change stays
    /// the rung that was running, so its instructions keep their state. Returns the errors that kept the edits from
    /// being finalized (the running routine is then as it was), or an empty list.
    /// </summary>
    public List<string> Finalize(Controller controller, Program program)
    {
        if (RoutineLanguage.Ladder != Original.Language)
        {
            // Text and diagrams keep nothing but what is in variables, so the new one takes the old one's place whole.
            var wrong = controller.VerifyText(program, Pending);
            if (0 == wrong.Count)
            {
                Original.Text = Pending.Text;
                Original.Diagram.CopyFrom(Pending.Diagram);
                Original.Compiled = Pending.Compiled;
            }
            return [.. wrong.Select(error => $"{(RoutineLanguage.StructuredText == Original.Language ? "Line" : "Number")} {error.Line}: {error.Message}")];
        }
        var before = Original.Rungs.ToList();
        var match = Match();
        var after = Pending.Rungs.Select(rung =>
        {
            if (!match.TryGetValue(rung, out var running))
            {
                return rung;
            }
            running.Comment = rung.Comment;
            return running;
        }).ToList();
        Original.Rungs.Clear();
        Original.Rungs.AddRange(after);
        var errors = controller.Verify();
        if (errors.Count > 0)
        {
            Original.Rungs.Clear();
            Original.Rungs.AddRange(before);
        }
        return errors;
    }

    /// <summary>Each pending rung's running rung with the same text, each running rung used once.</summary>
    private Dictionary<Rung, Rung> Match()
    {
        var unused = Original.Rungs.GroupBy(rung => rung.Text).ToDictionary(group => group.Key, group => new Queue<Rung>(group));
        var match = new Dictionary<Rung, Rung>();
        foreach (var rung in Pending.Rungs)
        {
            if (unused.TryGetValue(rung.Text, out var same) && same.Count > 0)
            {
                match[rung] = same.Dequeue();
            }
        }
        return match;
    }
}
