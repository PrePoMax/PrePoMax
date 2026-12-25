// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Linq;

namespace CaeMesh
{
    /// <summary>
    /// The mesh of quads of a region with four sides and one hole, made of eight blocks around the rows that follow the hole: one
    /// block between every side and the hole and one in every corner of the region. The four corners in which the rows meet the
    /// blocks are its only irregular nodes, and they lie Rows, Above or Below rows away from the hole and from the first and the
    /// third side. The sides are run counter-clockwise, and so is the hole.
    /// </summary>
    internal class QuadHoleFrame
    {
        // Variables                                                                                                    
        public const int MinNumOfRows = 2;
        private const int NumOfSmoothingSweeps = 40;
        private const double TargetCorner = 0.8;
        private const double WantedCorner = 0.7;
        private const double CornerWeight = 4;
        private readonly double[][][] _sides;
        private readonly double[][] _hole;
        private List<double[]> _points;
        private List<int[]> _elements;


        // Properties                                                                                                   
        /// <summary>The nodes: those of the sides in their order, those of the hole, and the inner ones.</summary>
        public double[][] Points { get { return _points.ToArray(); } }
        public int[][] Elements { get { return _elements.ToArray(); } }
        /// <summary>The mean distortion of the corners, 1 for squares, raised for a low worst corner.</summary>
        public double Score { get; private set; }


        // Constructors                                                                                                 
        /// <summary>
        /// The points of the sides from corner to corner, both included.
        /// </summary>
        public QuadHoleFrame(double[][][] sides, double[][] hole)
        {
            _sides = sides;
            _hole = hole;
        }


        // Methods                                                                                                      
        /// <summary>
        /// The layouts with the least numbers of rows for the numbers of elements on the first and the third side and around the
        /// hole; the second and the fourth side get the numbers the layout asks for, equal ones when so wanted.
        /// </summary>
        public static IEnumerable<QuadHoleFrameLayout> GetLayouts(int numOfFirst, int numOfThird, int numOfHole, bool isSecondFourth)
        {
            for (int second = 1; second < numOfHole; second++)
            {
                int last = isSecondFourth ? second : second + 2;
                for (int fourth = isSecondFourth ? second : Math.Max(1, second - 2); fourth <= last; fourth++)
                {
                    int twice = numOfHole - second - fourth + numOfFirst - numOfThird;
                    int first = twice / 2;
                    int third = first - numOfFirst + numOfThird;
                    int rest = numOfFirst - first;
                    if (twice % 2 != 0 || first < 1 || third < 1 || rest < 2) continue;
                    for (int start = Math.Max(1, rest / 2 - 1); start <= Math.Min(rest - 1, (rest + 1) / 2 + 1); start++)
                        yield return new QuadHoleFrameLayout(first, second, third, fourth, start, rest - start,
                                                             MinNumOfRows, MinNumOfRows, MinNumOfRows);
                }
            }
        }
        /// <summary>
        /// Lays the mesh; the sides have to have the numbers of elements of the layout.
        /// </summary>
        public void Lay(QuadHoleFrameLayout layout)
        {
            _points = new List<double[]>();
            _elements = new List<int[]>();
            // The nodes of the sides, the last one of a side being the first one of the next
            int[][] sides = new int[4][];
            int numOfSideNodes = _sides.Sum(side => side.Length - 1);
            for (int s = 0; s < 4; s++)
            {
                sides[s] = Enumerable.Range(_points.Count, _sides[s].Length).Select(node => node % numOfSideNodes).ToArray();
                _points.AddRange(_sides[s].Take(_sides[s].Length - 1).Select(point => (double[])point.Clone()));
            }
            int numOfHole = _hole.Length;
            int above = layout.Above;
            int below = layout.Below;
            // The nodes of the sides the frame around the hole faces, two for a corner of it
            List<(int Frame, int Node, int NumOfLayers)> faced = new List<(int, int, int)>();
            int third = layout.First + layout.Second;
            int[] corners = { 0, layout.First, third, third + layout.Third, numOfHole };
            int[] starts = { layout.Start, above, layout.End, below };
            int[] numsOfLayers = { above, layout.End, below, layout.Start };
            for (int s = 0; s < 4; s++)
                for (int j = 0; j <= corners[s + 1] - corners[s]; j++)
                    faced.Add(((corners[s] + j) % numOfHole, sides[s][starts[s] + j], numsOfLayers[s]));
            // The node of the hole the first corner of the frame faces
            int shift = Enumerable.Range(0, numOfHole).OrderBy(i => faced.Sum(entry =>
                GetSquaredDistance(_hole[(entry.Frame + i) % numOfHole], _points[entry.Node]))).First();
            int[] hole = new int[numOfHole + 1];
            int firstHole = _points.Count;
            _points.AddRange(_hole.Select(point => (double[])point.Clone()));
            for (int j = 0; j <= numOfHole; j++) hole[j] = firstHole + (j + shift) % numOfHole;
            int numOfFixed = _points.Count;
            int[] frame = new int[numOfHole + 1];
            foreach (var group in faced.GroupBy(entry => entry.Frame).OrderBy(group => group.Key))
            {
                double[] start = _points[hole[group.Key]];
                double[] point = new double[2];
                foreach (var entry in group)
                {
                    double share = (double)layout.Rows / (layout.Rows + entry.NumOfLayers);
                    for (int c = 0; c < 2; c++) point[c] += (start[c] + share * (_points[entry.Node][c] - start[c])) / group.Count();
                }
                frame[group.Key] = AddNode(point);
            }
            frame[numOfHole] = frame[0];
            // The lines from the sides to the corners of the frame
            int[] corner = corners.Select(j => frame[j]).ToArray();
            int[] firstLine = GetLine(sides[0][layout.Start], corner[0], above);
            int[] secondLine = GetLine(sides[0][layout.Start + layout.First], corner[1], above);
            int[] thirdLine = GetLine(sides[1][above], corner[1], layout.End);
            int[] fourthLine = GetLine(sides[1][above + layout.Second], corner[2], layout.End);
            int[] fifthLine = GetLine(sides[2][layout.End], corner[2], below);
            int[] sixthLine = GetLine(sides[2][layout.End + layout.Third], corner[3], below);
            int[] seventhLine = GetLine(sides[3][below], corner[3], layout.Start);
            int[] eighthLine = GetLine(sides[3][below + layout.Fourth], corner[0], layout.Start);
            // The blocks: the line along a side, the one across from it and the two between them
            AddBlock(GetPart(sides[0], 0, layout.Start), eighthLine, GetPart(sides[3], sides[3].Length - 1, -above), firstLine);
            AddBlock(GetPart(sides[0], layout.Start, layout.First), GetPart(frame, corners[0], layout.First), firstLine, secondLine);
            AddBlock(GetPart(sides[0], layout.Start + layout.First, layout.End), thirdLine.Reverse().ToArray(), secondLine,
                     GetPart(sides[1], 0, above));
            AddBlock(GetPart(sides[1], above, layout.Second), GetPart(frame, corners[1], layout.Second), thirdLine, fourthLine);
            AddBlock(GetPart(sides[1], above + layout.Second, below), fifthLine.Reverse().ToArray(), fourthLine,
                     GetPart(sides[2], 0, layout.End));
            AddBlock(GetPart(sides[2], layout.End, layout.Third), GetPart(frame, corners[2], layout.Third), fifthLine, sixthLine);
            AddBlock(GetPart(sides[2], layout.End + layout.Third, layout.Start), seventhLine.Reverse().ToArray(), sixthLine,
                     GetPart(sides[3], 0, below));
            AddBlock(GetPart(sides[3], below, layout.Fourth), GetPart(frame, corners[3], layout.Fourth), seventhLine, eighthLine);
            // The rows along the hole
            int[] seam = GetLine(frame[0], hole[0], layout.Rows);
            AddBlock(frame, hole, seam, seam);
            double[][] points = _points.ToArray();
            int[][] elements = _elements.ToArray();
            int[] freeNodes = Enumerable.Range(numOfFixed, points.Length - numOfFixed).ToArray();
            double worst = QuadSmoothing.SmoothRegion(points, elements, freeNodes, 1, NumOfSmoothingSweeps, TargetCorner);
            _points = points.ToList();
            Score = double.MaxValue;
            if (!(worst > 0)) return;
            // More elements than the sides and the hole ask for count against the mesh
            double size = _sides[0].Concat(_sides[2]).Count() + numOfHole - 2;
            size = (GetLength(_sides[0]) + GetLength(_sides[2]) + GetLength(_hole.Append(_hole[0]).ToArray())) / size;
            double numOfWanted = elements.Sum(element => GetArea(points, element)) / (size * size);
            Score = GetMeanDistortion(points, elements) * Math.Sqrt(Math.Max(1, elements.Length / numOfWanted)) +
                    CornerWeight * Math.Max(0, WantedCorner - worst);
        }
        private int AddNode(double[] point)
        {
            _points.Add(point);
            return _points.Count - 1;
        }
        private int[] GetLine(int first, int last, int numOfElements)
        {
            int[] line = new int[numOfElements + 1];
            line[0] = first;
            line[numOfElements] = last;
            for (int i = 1; i < numOfElements; i++)
            {
                double share = (double)i / numOfElements;
                line[i] = AddNode(Enumerable.Range(0, 2).Select(c => (1 - share) * _points[first][c] + share * _points[last][c])
                                            .ToArray());
            }
            return line;
        }
        /// <summary>
        /// The nodes from the given place on for the number of elements, backwards for a negative one.
        /// </summary>
        private static int[] GetPart(int[] nodes, int start, int numOfElements)
        {
            int step = Math.Sign(numOfElements);
            return Enumerable.Range(0, Math.Abs(numOfElements) + 1).Select(i => nodes[start + step * i]).ToArray();
        }
        /// <summary>
        /// The elements between two lines of as many elements, joined at their starts and at their ends by two others.
        /// </summary>
        private void AddBlock(int[] near, int[] far, int[] starts, int[] ends)
        {
            int n = near.Length - 1;
            int m = starts.Length - 1;
            int[] previous = near;
            for (int j = 1; j <= m; j++)
            {
                double v = (double)j / m;
                int[] next = far;
                if (j < m)
                {
                    next = new int[n + 1];
                    next[0] = starts[j];
                    next[n] = ends[j];
                    for (int i = 1; i < n; i++)
                    {
                        double u = (double)i / n;
                        next[i] = AddNode(Enumerable.Range(0, 2).Select(c =>
                            (1 - v) * _points[near[i]][c] + v * _points[far[i]][c] +
                            (1 - u) * _points[starts[j]][c] + u * _points[ends[j]][c] -
                            (1 - u) * ((1 - v) * _points[near[0]][c] + v * _points[far[0]][c]) -
                            u * ((1 - v) * _points[near[n]][c] + v * _points[far[n]][c])).ToArray());
                    }
                }
                for (int i = 0; i < n; i++) _elements.Add(new[] { previous[i], previous[i + 1], next[i + 1], next[i] });
                previous = next;
            }
        }
        private static double GetMeanDistortion(double[][] points, int[][] elements)
        {
            double sum = 0;
            foreach (int[] element in elements)
            {
                for (int c = 0; c < 4; c++)
                {
                    double[] node = points[element[c]];
                    double[] next = points[element[(c + 1) % 4]];
                    double[] previous = points[element[(c + 3) % 4]];
                    double[] a = { next[0] - node[0], next[1] - node[1] };
                    double[] b = { previous[0] - node[0], previous[1] - node[1] };
                    sum += (a[0] * a[0] + a[1] * a[1] + b[0] * b[0] + b[1] * b[1]) / (2 * (a[0] * b[1] - a[1] * b[0]));
                }
            }
            return sum / (4 * elements.Length);
        }
        private static double GetArea(double[][] points, int[] element)
        {
            double area = 0;
            for (int c = 0; c < element.Length; c++)
            {
                double[] a = points[element[c]];
                double[] b = points[element[(c + 1) % element.Length]];
                area += 0.5 * (a[0] * b[1] - b[0] * a[1]);
            }
            return area;
        }
        private static double GetLength(double[][] line)
        {
            return Enumerable.Range(1, line.Length - 1).Sum(i => Math.Sqrt(GetSquaredDistance(line[i - 1], line[i])));
        }
        private static double GetSquaredDistance(double[] a, double[] b)
        {
            return (a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]);
        }
    }
}
