// Part of the LaserGRBL native port. Free software under the GPLv3 or later, without any warranty. See LICENSE.md.
//
// Follows spindle_compute_pwm_value in spindle_control.c of GRBL 1.1h (https://github.com/gnea/grbl at bfb67f0), GPLv3 or later:
// Copyright (c) 2012-2017 Sungeun K. Jeon for Gnea Research LLC, Copyright (c) 2009-2011 Simen Svale Skogsrud.

namespace Protocol;

/// <summary>
/// What GRBL makes of an S value. A percentage is the share of time that the laser is switched on, which is not its optical power.
/// </summary>
/// <param name="Max">$30</param>
/// <param name="Min">$31</param>
public readonly record struct PowerScale(decimal Max, decimal Min)
{
    /// <summary>The steps of the Arduino version.</summary>
    private const int Steps = 255;

    /// <summary>If false, GRBL gives full power for every S, also for 0.</summary>
    public bool IsValid => Max > Min;

    /// <summary>The step of 255 that GRBL switches on, 0 for off.</summary>
    public int Step(decimal s)
    {
        if (!IsValid || s >= Max) return Steps;
        if (s <= 0) return 0;
        return s <= Min ? 1 : 1 + (int)((s - Min) * (Steps - 1) / (Max - Min));
    }

    /// <summary>GRBL raises this S to its lowest power.</summary>
    public bool IsLowest(decimal s) => IsValid && s > 0 && s <= Min;

    public decimal Percent(decimal s)
    {
        if (!IsValid || s >= Max) return 100;
        if (s <= 0) return 0;
        return s <= Min ? 100m / Steps : 100 * (s - Min) / (Max - Min);
    }

    /// <summary>The S that gives a percentage. 0 stays 0.</summary>
    public decimal PowerFor(decimal percent) => percent <= 0 ? 0 : Min + percent * (Max - Min) / 100;
}
