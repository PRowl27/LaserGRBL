//Copyright (c) 2016-2021 Diego Settimi - https://github.com/arkypita/

// This program is free software; you can redistribute it and/or modify  it under the terms of the GPLv3 General Public License as published by  the Free Software Foundation; either version 3 of the License, or (at  your option) any later version.
// This program is distributed in the hope that it will be useful, but  WITHOUT ANY WARRANTY; without even the implied warranty of  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GPLv3  General Public License for more details.
// You should have received a copy of the GPLv3 General Public License  along with this program; if not, write to the Free Software  Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA 02111-1307,  USA. using System;

// Modified 2026-12-30 for the LaserGRBL native port. Based on LaserGRBL/GrblFile.cs at upstream commit 1f9337b.
// Changed: loading runs on the caller's thread and lets exceptions through. Upstream uses its own thread and logs them.
// Changed 2026-12-31: ranges include the start of a cut and leave out arcs from before the laser was on, which fixes the
// defects D6 and D12. Lines that GRBL refuses are listed. See docs/planning/phases/02c-parser-corrections.md.
// Changed 2027-01-01: remembers the powers, the highest feed rate and the lines with $, for the checks before a job.
// Left out: loading events and drawing (Phase 03); saving and raster conversion (Phase 07); SVG conversion (Phase 08);
// test patterns.

using System.Collections;
using System.Drawing;

namespace Core.GCode
{
	/// <summary>A line that GRBL refuses. Nothing on it is carried out.</summary>
	/// <param name="LineNumber">The number of the line in its file, starting at 1 and counting blank lines.</param>
	/// <param name="ErrorCode">The number of the error that GRBL answers.</param>
	public sealed record GCodeProblem(int LineNumber, string Text, int ErrorCode);

	/// <summary>A G-code program: its commands, the area they cover and the time they take.</summary>
	public class GrblFile : IEnumerable<GrblCommand>
	{
		public enum CartesianQuadrant { I, II, III, IV, Mix, Unknown }

		private List<GrblCommand> list = new List<GrblCommand>();
		private ProgramRange mRange = new ProgramRange();
		private TimeSpan mEstimatedTotalTime;
		private List<int> mLineNumbers = new List<int>(); //in the file, for each command
		private List<GCodeProblem> mProblems = new List<GCodeProblem>();
		private Dictionary<decimal, int> mPowers = new Dictionary<decimal, int>();
		private List<int> mControllerLines = new List<int>();
		public List<GrblCommand> Commands => list;

		/// <summary>The number of each command's line in its file, starting at 1 and counting blank lines.</summary>
		public IReadOnlyList<int> LineNumbers => mLineNumbers;

		/// <summary>Every S above 0 in the program, and on how many lines it is.</summary>
		public IReadOnlyDictionary<decimal, int> Powers => mPowers;

		/// <summary>The highest feed rate that the program uses, in mm/min. Without lines in G93 mode.</summary>
		public decimal MaxFeed { get; private set; }

		/// <summary>The numbers of the lines that start with $. They are commands for the controller, not G-code.</summary>
		public IReadOnlyList<int> ControllerLines => mControllerLines;

		/// <summary>The lines that GRBL refuses. A line with only a "%" is not listed, because it means nothing.</summary>
		public IReadOnlyList<GCodeProblem> Problems => mProblems;

		/// <summary>The program uses positions that only the controller knows, so ranges can be wrong.</summary>
		public bool PositionIsUncertain { get; private set; }

		/// <summary>Loads and analyzes a file. As upstream, a file that does not exist gives no commands and no error.</summary>
		/// <param name="append">Add to the commands already loaded instead of replacing them.</param>
		/// <param name="maxRateX">The controller's X axis maximum rate, in mm/min.</param>
		/// <param name="supportPWM">Upstream's "Support Hardware PWM" setting.</param>
		/// <param name="cancel">Stops with an exception. The program is incomplete then and must not be used.</param>
		public void LoadFile(string filename, bool append, decimal maxRateX = GrblCommand.StatePositionBuilder.DefaultMaxRateX, bool supportPWM = true, CancellationToken cancel = default)
		{
			using TextReader reader = File.Exists(filename) ? new StreamReader(filename) : TextReader.Null;
			Load(reader, append, maxRateX, supportPWM, cancel);
		}

		/// <summary>Loads and analyzes G-code from a reader. The parameters are the same as for <see cref="LoadFile"/>.</summary>
		public void Load(TextReader reader, bool append, decimal maxRateX = GrblCommand.StatePositionBuilder.DefaultMaxRateX, bool supportPWM = true, CancellationToken cancel = default)
		{
			if (!append)
			{
				list.Clear();
				mLineNumbers.Clear();
			}

			mRange.ResetRange();
			string? line;
			int number = 0;
			while ((line = reader.ReadLine()) != null)
			{
				if (++number % LinesPerCancelCheck == 0)
					cancel.ThrowIfCancellationRequested();

				if ((line = line.Trim()).Length > 0)
				{
					GrblCommand cmd = new GrblCommand(line);
					if (!cmd.IsEmpty)
					{
						list.Add(cmd);
						mLineNumbers.Add(number);
					}
				}
			}

			Analyze(maxRateX, supportPWM, cancel);
		}

		private const int LinesPerCancelCheck = 1000;

		public int Count
		{ get { return list.Count; } }

		public TimeSpan EstimatedTime { get { return mEstimatedTotalTime; } }

		//  II | I
		// ---------
		// III | IV
		public CartesianQuadrant Quadrant
		{
			get
			{
				if (!mRange.DrawingRange.ValidRange)
					return CartesianQuadrant.Unknown;
				else if (mRange.DrawingRange.X.Min >= 0 && mRange.DrawingRange.Y.Min >= 0)
					return CartesianQuadrant.I;
				else if (mRange.DrawingRange.X.Max <= 0 && mRange.DrawingRange.Y.Min >= 0)
					return CartesianQuadrant.II;
				else if (mRange.DrawingRange.X.Max <= 0 && mRange.DrawingRange.Y.Max <= 0)
					return CartesianQuadrant.III;
				else if (mRange.DrawingRange.X.Min >= 0 && mRange.DrawingRange.Y.Max <= 0)
					return CartesianQuadrant.IV;
				else
					return CartesianQuadrant.Mix;
			}
		}

		private void Analyze(decimal maxRateX, bool supportPWM, CancellationToken cancel) //analyze the file and build global range and timing for each command
		{
			GrblCommand.StatePositionBuilder spb = new GrblCommand.StatePositionBuilder(supportPWM);

			mRange.ResetRange();
			mRange.UpdateXYRange("X0", "Y0", false);
			mEstimatedTotalTime = TimeSpan.Zero;
			mProblems.Clear();
			mPowers.Clear();
			mControllerLines.Clear();
			MaxFeed = 0;

			for (int i = 0; i < list.Count; i++)
			{
				if (i % LinesPerCancelCheck == 0)
					cancel.ThrowIfCancellationRequested();

				GrblCommand cmd = list[i];
				string text = cmd.Command;
				(decimal startX, decimal startY) = (spb.X.Number, spb.Y.Number);
				try
				{
					cmd.BuildHelper();
					TimeSpan delay = spb.AnalyzeCommand(cmd, true, maxRateX);

					if (cmd.Error != null)
					{
						if (!cmd.IsProgramMarker)
							mProblems.Add(new GCodeProblem(mLineNumbers[i], text, cmd.Error.Value));
					}
					else
					{
						if (cmd.IsGrblCommand)
							mControllerLines.Add(mLineNumbers[i]);
						else if (cmd.S is { Number: > 0 } power)
							mPowers[power.Number] = mPowers.GetValueOrDefault(power.Number) + 1;
						if (spb.G1G2G3 && spb.FeedPerMinute && cmd.IsMovement)
							MaxFeed = Math.Max(MaxFeed, spb.F.Number);

						mRange.UpdateSRange(spb.S);

						if (spb.LineBurned)
							mRange.DrawingRange.UpdateRange(startX, startY);
						if (spb.LastArcHelperResult != null)
							mRange.UpdateXYRange(spb.LastArcHelperResult.BBox.X, spb.LastArcHelperResult.BBox.Y, spb.LastArcHelperResult.BBox.Width, spb.LastArcHelperResult.BBox.Height, spb.LineBurned);
						else
							mRange.UpdateXYRange(spb.X, spb.Y, spb.LineBurned);
					}

					mEstimatedTotalTime = delay < TimeSpan.MaxValue - mEstimatedTotalTime ? mEstimatedTotalTime + delay : TimeSpan.MaxValue;
					cmd.SetOffset(mEstimatedTotalTime);
				}
				finally { cmd.DeleteHelper(); }
			}
			PositionIsUncertain = spb.PositionIsUncertain;
		}

		public IEnumerator<GrblCommand> GetEnumerator()
		{ return list.GetEnumerator(); }

		IEnumerator IEnumerable.GetEnumerator()
		{ return list.GetEnumerator(); }

		public ProgramRange Range { get { return mRange; } }

		public GrblCommand this[int index]
		{ get { return list[index]; } }
	}

	public class ProgramRange
	{
		public class XYRange
		{
			public class Range
			{
				public decimal Min;
				public decimal Max;

				public Range()
				{ ResetRange(); }

				public void UpdateRange(decimal val)
				{
					Min = Math.Min(Min, val);
					Max = Math.Max(Max, val);
				}

				public void ResetRange()
				{
					Min = decimal.MaxValue;
					Max = decimal.MinValue;
				}

				public bool ValidRange
				{ get { return Min != decimal.MaxValue && Max != decimal.MinValue; } }
			}

			public Range X = new Range();
			public Range Y = new Range();

			public void UpdateRange(GrblCommand.Element? x, GrblCommand.Element? y)
			{
				if (x != null) X.UpdateRange(x.Number);
				if (y != null) Y.UpdateRange(y.Number);
			}

			internal void UpdateRange(decimal x, decimal y)
			{
				X.UpdateRange(x);
				Y.UpdateRange(y);
			}

			internal void UpdateRange(double rectX, double rectY, double rectW, double rectH)
			{
				X.UpdateRange((decimal)rectX);
				X.UpdateRange((decimal)(rectX + rectW));

				Y.UpdateRange((decimal)rectY);
				Y.UpdateRange((decimal)(rectY + rectH));
			}

			public void ResetRange()
			{
				X.ResetRange();
				Y.ResetRange();
			}

			public bool ValidRange
			{ get { return X.ValidRange && Y.ValidRange; } }

			public decimal Width
			{ get { return X.Max - X.Min; } }

			public decimal Height
			{ get { return Y.Max - Y.Min; } }

			public PointF Center
			{
				get
				{
					if (ValidRange)
						return new PointF((float)X.Min + (float)Width / 2.0f, (float)Y.Min + (float)Height / 2.0f);
					else
						return new PointF(0, 0);
				}
			}
		}

		public class SRange
		{
			public class Range
			{
				public decimal Min;
				public decimal Max;

				public Range()
				{ ResetRange(); }

				public void UpdateRange(decimal val)
				{
					Min = Math.Min(Min, val);
					Max = Math.Max(Max, val);
				}

				public void ResetRange()
				{
					Min = decimal.MaxValue;
					Max = decimal.MinValue;
				}

				public bool ValidRange
				{ get { return Min != Max && Min != decimal.MaxValue && Max != decimal.MinValue && Max > 0; } }
			}

			public Range S = new Range();

			public void UpdateRange(decimal s)
			{
				S.UpdateRange(s);
			}

			public void ResetRange()
			{
				S.ResetRange();
			}

			public bool ValidRange
			{ get { return S.ValidRange; } }
		}

		public XYRange DrawingRange = new XYRange();
		public XYRange MovingRange = new XYRange();
		public SRange SpindleRange = new SRange();

		public void UpdateXYRange(GrblCommand.Element? X, GrblCommand.Element? Y, bool drawing)
		{
			if (drawing) DrawingRange.UpdateRange(X, Y);
			MovingRange.UpdateRange(X, Y);
		}

		internal void UpdateXYRange(double rectX, double rectY, double rectW, double rectH, bool drawing)
		{
			if (drawing) DrawingRange.UpdateRange(rectX, rectY, rectW, rectH);
			MovingRange.UpdateRange(rectX, rectY, rectW, rectH);
		}

		public void UpdateSRange(GrblCommand.Element? S)
		{ if (S != null) SpindleRange.UpdateRange(S.Number); }

		public void ResetRange()
		{
			DrawingRange.ResetRange();
			MovingRange.ResetRange();
			SpindleRange.ResetRange();
		}
	}
}
