// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private async Task<ImmutableArray<MacroControl>?> EditMacroControls(Window owner, EffectRecipe recipe,
        ImmutableArray<MacroControl> initial, Action<EffectRecipe> preview = null)
    {
        var parameters = recipe.Steps.SelectMany((step, i) => step.Resolve().Ps.Select((p, j) =>
            (Index: i, step.Effect, Param: p, Number: j)))
            .Where(t => EffectTweenSettings.IsNumeric(t.Param)).ToArray();
        if (parameters.Length == 0)
        {
            await Dialogs.Info(owner, "Map controls", "This recipe has no numeric parameters.");
            return null;
        }

        var panel = new StackPanel { Spacing = 8 };
        var dialog = WorkflowWindow("Map controls", 590, 560, panel);
        var macros = initial.ToList();
        var targets = new ListBox { Height = 115 };
        var name = new TextBox { Text = "Amount", MaxLength = 80, MinWidth = 180 };
        var amount = WorkflowNumber(50);
        amount.Minimum = 0; amount.Maximum = 100;
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = 50, SmallChange = 1 };
        AutomationProperties.SetName(slider, "Control amount");
        var parameter = new ComboBox { ItemsSource = parameters.Select(t =>
            $"{t.Index + 1}. {t.Effect} / {t.Param.Name}").ToArray() };
        var low = WorkflowNumber();
        var high = WorkflowNumber();
        var smooth = new CheckBox { Content = "Ease in and out" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var map = new Button { Content = "Link parameter" };
        var remove = new Button { Content = "Unlink" };
        var save = new Button { Content = "Export as sequence…" };
        var apply = new Button { Content = "Use controls", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };

        EditStep Current() => new(EditAction.ReplaceStack, Recipe: recipe, Controls: macros.ToImmutableArray());
        int Named() => macros.FindIndex(m => m.Name.Equals(name.Text?.Trim(), StringComparison.OrdinalIgnoreCase));
        var rows = new List<(MacroControl Macro, EffectBinding Target)>();
        void Refresh()
        {
            rows = macros.SelectMany(m => m.Targets.Select(t => (m, t))).ToList();
            targets.ItemsSource = rows.Select(r =>
                $"{r.Macro.Name} → {r.Target.Step + 1}. {r.Target.Effect} / " +
                $"{recipe.Steps[r.Target.Step].Resolve().Ps[r.Target.Parameter].Name} " +
                $"({r.Target.Low} → {r.Target.High})").ToArray();
            remove.IsEnabled = false;
            status.Text = "Reuse a name to drive multiple parameters. Reverse the endpoints for an inverse link.";
            preview?.Invoke(Current().Resolve());
        }
        parameter.SelectionChanged += (_, _) =>
        {
            if (parameter.SelectedIndex < 0) return;
            var p = parameters[parameter.SelectedIndex].Param;
            foreach (var field in new[] { low, high })
            {
                field.Minimum = decimal.MinValue;
                field.Maximum = (decimal)p.Max;
                field.Minimum = (decimal)p.Min;
                field.Increment = p.Int ? 1 : .01m;
            }
            low.Value = (decimal)p.Min; high.Value = (decimal)p.Max;
        };
        targets.SelectionChanged += (_, _) =>
        {
            if ((uint)targets.SelectedIndex >= rows.Count) return;
            var row = rows[targets.SelectedIndex];
            remove.IsEnabled = true;
            name.Text = row.Macro.Name;
            amount.Value = (decimal)row.Macro.Percent;
            parameter.SelectedIndex = Array.FindIndex(parameters, t =>
                t.Index == row.Target.Step && t.Number == row.Target.Parameter);
            low.Value = (decimal)row.Target.Low; high.Value = (decimal)row.Target.High;
            smooth.IsChecked = row.Target.Smooth;
        };
        slider.ValueChanged += (_, e) => amount.Value = (decimal)Math.Round(e.NewValue, 3);
        amount.ValueChanged += (_, e) =>
        {
            if (e.NewValue == null) return;
            double value = (double)e.NewValue;
            slider.Value = value;
            int index = Named();
            if (index < 0) return;
            macros[index] = macros[index] with { Percent = value };
            preview?.Invoke(Current().Resolve());
        };

        void Unlink(int index)
        {
            var row = rows[index];
            var macro = macros.Single(m => m.Name == row.Macro.Name);
            int at = macros.IndexOf(macro);
            if (macro.Targets.Length == 1) macros.RemoveAt(at);
            else macros[at] = macro with { Targets = macro.Targets.Remove(row.Target) };
        }
        remove.Click += (_, _) =>
        {
            if (targets.SelectedIndex < 0) return;
            Unlink(targets.SelectedIndex);
            Refresh();
        };
        map.Click += (_, _) =>
        {
            var before = macros.ToList();
            try
            {
                var t = parameters[parameter.SelectedIndex];
                var binding = new EffectBinding(t.Index, t.Effect, t.Number,
                    (double)low.Value.Value, (double)high.Value.Value, smooth.IsChecked == true);
                int previous = rows.FindIndex(r => r.Target.Step == t.Index && r.Target.Parameter == t.Number);
                if (previous >= 0) Unlink(previous);
                int i = Named();
                var macro = new MacroControl(name.Text?.Trim(), (double)amount.Value.Value, [binding]);
                if (i < 0) macros.Add(macro);
                else macros[i] = macro with { Targets = macros[i].Targets.Add(binding) };
                Current().Resolve();
                Refresh();
            }
            catch (Exception ex) when (PortableWorkspace.IsFileError(ex))
            {
                macros = before;
                status.Text = ex.Message;
            }
        };
        save.Click += async (_, _) =>
        {
            try
            {
                var sequence = new EditingSequence(1, recipe.Name, EditScope.Active, [Current()]);
                await PortableWorkspace.Export(dialog, "Mapped effects", ".gmpseq", sequence.Encode());
            }
            catch (Exception ex) when (PortableWorkspace.IsFileError(ex)) { status.Text = ex.Message; }
        };
        apply.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close();
        panel.Children.Add(WorkflowField("Linked parameters", targets));
        panel.Children.Add(WorkflowRow(WorkflowField("Control name", name), WorkflowField("Amount (%)", amount)));
        panel.Children.Add(slider);
        panel.Children.Add(WorkflowField("Effect parameter", parameter));
        panel.Children.Add(WorkflowRow(WorkflowField("At 0%", low), WorkflowField("At 100%", high), smooth));
        panel.Children.Add(WorkflowRow(map, remove));
        panel.Children.Add(status);
        panel.Children.Add(WorkflowRow(save, apply, cancel));
        parameter.SelectedIndex = 0;
        Refresh();
        if (rows.Count > 0) targets.SelectedIndex = 0;
        return await dialog.ShowDialog<bool>(owner) ? macros.ToImmutableArray() : null;
    }
}
