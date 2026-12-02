// <copyright file="DialScale.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Ledger;

/// <summary>
/// An analog dial's scale (founder, December 1: "a real, analog thermostat control"): the arc runs from about 7 o'clock,
/// through 12, to about 5 o'clock, 300 degrees in all.  A setting is a fraction of the way along it, on a straight
/// (linear) or a logarithmic scale; both dials are straight now (founder, December 2).
/// </summary>
/// <param name="Minimum">The setting at the start of the arc.</param>
/// <param name="Maximum">The setting at its end.</param>
/// <param name="Step">The smallest change (a whole company, a whole percent).</param>
/// <param name="Logarithmic">Whether equal turns multiply the setting (true) or add to it.</param>
/// <param name="ZeroStop">
/// With a logarithmic scale from 0: the first notch of the turn is zero, and the logarithmic scale runs from 1 (founder,
/// December 1: a personal index of no companies shows no stocks; the first turn brings the first company).
/// </param>
public sealed record DialScale(decimal Minimum, decimal Maximum, decimal Step, bool Logarithmic = false, bool ZeroStop = false)
{
    /// <summary>Where the arc starts, in degrees clockwise from 12 o'clock (about 7 o'clock).</summary>
    public const double StartAngle = -150;

    /// <summary>How far the arc turns, in degrees.</summary>
    public const double Sweep = 300;

    /// <summary>The share of the arc a zero stop takes: 1 sits this far along, 0 at the start.</summary>
    public const double ZeroShare = 0.04;

    private bool HasZeroStop => this.Logarithmic && this.ZeroStop && this.Minimum == 0m;

    /// <summary>How far along the arc a setting sits, from 0 to 1.</summary>
    /// <param name="value">The setting.</param>
    /// <returns>The fraction of the arc.</returns>
    public double FractionOf(decimal value)
    {
        var clamped = Math.Clamp(value, this.Minimum, this.Maximum);
        if (this.Maximum <= this.Minimum)
        {
            return 0;
        }

        if (this.HasZeroStop)
        {
            return clamped < 1m ? 0 : ZeroShare + ((1 - ZeroShare) * Math.Log((double)clamped) / Math.Log((double)this.Maximum));
        }

        return this.Logarithmic
            ? Math.Log((double)(clamped / this.Minimum)) / Math.Log((double)(this.Maximum / this.Minimum))
            : (double)((clamped - this.Minimum) / (this.Maximum - this.Minimum));
    }

    /// <summary>
    /// The settings the dial can take, each a tick on its scale (founder, December 2: five ticks from 0 to 5, five from 5 to
    /// 10, fifteen from 10 to 25, and so on; the dial lands only on a tick): every step from the start to the end.
    /// </summary>
    /// <returns>The settings, in order.</returns>
    public IReadOnlyList<decimal> Ticks()
    {
        var ticks = new List<decimal>();
        for (var value = this.Minimum; value <= this.Maximum; value += this.Step)
        {
            ticks.Add(value);
        }

        return ticks;
    }

    /// <summary>The setting at a fraction of the arc: the tick nearest to it along the arc.</summary>
    /// <param name="fraction">The fraction of the arc (outside 0 to 1 is taken as the nearer end).</param>
    /// <returns>The setting.</returns>
    public decimal ValueAt(double fraction)
    {
        var along = double.IsNaN(fraction) ? 0 : Math.Clamp(fraction, 0, 1);
        return this.Ticks().MinBy(tick => Math.Abs(this.FractionOf(tick) - along));
    }

    /// <summary>A setting to the nearest step, within the scale.</summary>
    /// <param name="value">The setting.</param>
    /// <returns>The setting on the scale.</returns>
    public decimal Snap(decimal value)
    {
        var steps = Math.Round((value - this.Minimum) / this.Step, 0, MidpointRounding.AwayFromZero);
        return Math.Clamp(this.Minimum + (steps * this.Step), this.Minimum, this.Maximum);
    }

    /// <summary>The angle of a setting, in degrees clockwise from 12 o'clock.</summary>
    /// <param name="value">The setting.</param>
    /// <returns>The angle.</returns>
    public double AngleOf(decimal value) => StartAngle + (Sweep * this.FractionOf(value));

    /// <summary>
    /// The next setting a key asks for: one step either way (the arrow keys), the next mark either way (Page Up and Page
    /// Down), or an end (Home and End).
    /// </summary>
    /// <param name="value">The setting now.</param>
    /// <param name="key">The key's name, as the browser gives it.</param>
    /// <param name="marks">The scale's marks.</param>
    /// <returns>The new setting; the same one for any other key.</returns>
    public decimal AfterKey(decimal value, string key, IReadOnlyList<decimal> marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        return key switch
        {
            "ArrowUp" or "ArrowRight" => this.Snap(value + this.Step),
            "ArrowDown" or "ArrowLeft" => this.Snap(value - this.Step),
            "PageUp" => marks.Where(mark => mark > value).DefaultIfEmpty(this.Maximum).Min(),
            "PageDown" => marks.Where(mark => mark < value).DefaultIfEmpty(this.Minimum).Max(),
            "Home" => this.Minimum,
            "End" => this.Maximum,
            _ => value,
        };
    }
}
