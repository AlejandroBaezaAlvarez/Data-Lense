using System;
using System.Collections.Generic;
using UnityEngine;

namespace DataLense.Tracking
{
    public class ArUcoDetector
    {
        private int width;
        private int height;
        private byte[] grayBuffer;
        private byte[] threshBuffer;
        private int[] integralBuffer;

        public struct MarkerCandidate
        {
            public Vector2[] corners; // 4 esquinas en orden horario (TL, TR, BR, BL)
            public int id;
            public int hammingDistance;
        }

        public void Initialize(int imageWidth, int imageHeight)
        {
            width = imageWidth;
            height = imageHeight;
            int total = width * height;
            if (grayBuffer == null || grayBuffer.Length != total)
            {
                grayBuffer = new byte[total];
                threshBuffer = new byte[total];
                integralBuffer = new int[(width + 1) * (height + 1)];
            }
        }

        /// <summary>
        /// Detecta el marcador ArUco especificado en un búfer de píxeles Color32.
        /// </summary>
        public bool DetectMarker(Color32[] pixels, int imgWidth, int imgHeight, ArUcoDictionaryType dict, int targetId, out Vector2[] outCorners)
        {
            outCorners = null;
            if (pixels == null || pixels.Length != imgWidth * imgHeight)
                return false;

            if (width != imgWidth || height != imgHeight)
                Initialize(imgWidth, imgHeight);

            // 1. Convertir a escala de grises
            ConvertToGrayscale(pixels);

            // 2. Umbralizado adaptativo usando imagen integral (método de Bradley-Roth)
            AdaptiveThreshold(windowSizeFraction: 0.12f, thresholdPercentage: 0.10f);

            // 3. Encontrar contornos cerrados de 4 lados (cuadriláteros candidatos)
            List<Vector2[]> quads = FindQuadrilaterals();

            // 4. Muestrear la cuadrícula de bits de cada cuadrilátero y decodificar
            int bestHamming = int.MaxValue;
            Vector2[] bestCorners = null;

            int gridSize = ArUcoDictionary.GetMarkerGridSize(dict);
            int totalCells = gridSize + 2; // Incluye 1 celda de borde negro en todo el perímetro

            foreach (var quad in quads)
            {
                // Verificar que el cuadrilátero sea convexo y en sentido horario
                Vector2[] orderedCorners = OrderCornersClockwise(quad);
                if (orderedCorners == null) continue;

                // Muestrear celda de borde y bits internos
                bool isValidMarker = SampleAndDecode(orderedCorners, dict, targetId, totalCells, gridSize, out int rotSteps, out int hamming);
                if (isValidMarker && hamming < bestHamming)
                {
                    bestHamming = hamming;
                    // Rotar las esquinas para que la esquina 0 sea el Top-Left canónico del marcador
                    bestCorners = CanonicalizeCorners(orderedCorners, rotSteps);
                }
            }

            if (bestCorners != null)
            {
                outCorners = bestCorners;
                return true;
            }

            return false;
        }

        private void ConvertToGrayscale(Color32[] pixels)
        {
            int len = pixels.Length;
            for (int i = 0; i < len; i++)
            {
                // Y = 0.299 R + 0.587 G + 0.114 B
                grayBuffer[i] = (byte)((pixels[i].r * 77 + pixels[i].g * 150 + pixels[i].b * 29) >> 8);
            }
        }

        private void AdaptiveThreshold(float windowSizeFraction, float thresholdPercentage)
        {
            int s = Mathf.Max(5, (int)(width * windowSizeFraction));
            int s2 = s / 2;

            // Calcular imagen integral
            int w1 = width + 1;
            for (int x = 0; x <= width; x++) integralBuffer[x] = 0;

            for (int y = 0; y < height; y++)
            {
                int rowSum = 0;
                int prevYIdx = y * w1;
                int curYIdx = (y + 1) * w1;
                integralBuffer[curYIdx] = 0;

                int imgRowIdx = y * width;
                for (int x = 0; x < width; x++)
                {
                    rowSum += grayBuffer[imgRowIdx + x];
                    integralBuffer[curYIdx + x + 1] = integralBuffer[prevYIdx + x + 1] + rowSum;
                }
            }

            // Umbralizar
            for (int y = 0; y < height; y++)
            {
                int y1 = Mathf.Max(0, y - s2);
                int y2 = Mathf.Min(height - 1, y + s2);
                int y1_w1 = y1 * w1;
                int y2_w1 = (y2 + 1) * w1;

                int rowIdx = y * width;
                for (int x = 0; x < width; x++)
                {
                    int x1 = Mathf.Max(0, x - s2);
                    int x2 = Mathf.Min(width - 1, x + s2);

                    int count = (x2 - x1 + 1) * (y2 - y1 + 1);
                    int sum = integralBuffer[y2_w1 + x2 + 1] - integralBuffer[y1_w1 + x2 + 1]
                            - integralBuffer[y2_w1 + x1] + integralBuffer[y1_w1 + x1];

                    byte pixelVal = grayBuffer[rowIdx + x];
                    // Si el píxel es significativamente más oscuro que el promedio local => 0 (negro), sino => 255 (blanco)
                    threshBuffer[rowIdx + x] = (pixelVal * count <= sum * (1.0f - thresholdPercentage)) ? (byte)0 : (byte)255;
                }
            }
        }

        private List<Vector2[]> FindQuadrilaterals()
        {
            List<Vector2[]> candidates = new List<Vector2[]>();
            bool[] visited = new bool[width * height];

            int minPerimeter = 60;
            int maxPerimeter = (width + height) * 2;

            // Muestrear la imagen para encontrar bordes de componentes
            int step = 3;
            for (int y = 5; y < height - 5; y += step)
            {
                int rowIdx = y * width;
                for (int x = 5; x < width - 5; x += step)
                {
                    int idx = rowIdx + x;
                    // Detectar transición de blanco a negro para iniciar trazado de contorno
                    if (threshBuffer[idx] == 0 && threshBuffer[idx - 1] == 255 && !visited[idx])
                    {
                        List<Vector2> contour = TraceContour(x, y, visited);
                        if (contour != null && contour.Count >= 20)
                        {
                            float perim = CalculatePerimeter(contour);
                            if (perim >= minPerimeter && perim <= maxPerimeter)
                            {
                                Vector2[] quad = ApproximatePolygon4(contour, perim * 0.04f);
                                if (quad != null)
                                {
                                    candidates.Add(quad);
                                }
                            }
                        }
                    }
                }
            }

            return candidates;
        }

        private static readonly int[] dx8 = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] dy8 = { 0, 1, 1, 1, 0, -1, -1, -1 };

        private List<Vector2> TraceContour(int startX, int startY, bool[] visited)
        {
            List<Vector2> contour = new List<Vector2>();
            int curX = startX;
            int curY = startY;
            int curDir = 0;

            int maxSteps = 4000;
            int steps = 0;

            contour.Add(new Vector2(curX, curY));
            visited[curY * width + curX] = true;

            while (steps++ < maxSteps)
            {
                int nextDir = -1;
                for (int i = 0; i < 8; i++)
                {
                    int dir = (curDir + i) % 8;
                    int nx = curX + dx8[dir];
                    int ny = curY + dy8[dir];

                    if (nx >= 0 && nx < width && ny >= 0 && ny < height)
                    {
                        if (threshBuffer[ny * width + nx] == 0)
                        {
                            nextDir = dir;
                            curX = nx;
                            curY = ny;
                            break;
                        }
                    }
                }

                if (nextDir == -1) break;

                contour.Add(new Vector2(curX, curY));
                visited[curY * width + curX] = true;

                if (curX == startX && curY == startY && contour.Count > 10)
                {
                    return contour;
                }

                curDir = (nextDir + 6) % 8; // Iniciar siguiente búsqueda hacia la izquierda
            }

            return contour.Count > 20 ? contour : null;
        }

        private float CalculatePerimeter(List<Vector2> pts)
        {
            float len = 0;
            int count = pts.Count;
            for (int i = 0; i < count; i++)
            {
                len += Vector2.Distance(pts[i], pts[(i + 1) % count]);
            }
            return len;
        }

        private Vector2[] ApproximatePolygon4(List<Vector2> contour, float epsilon)
        {
            List<Vector2> simplified = RamerDouglasPeucker(contour, epsilon);
            if (simplified.Count == 4)
            {
                return simplified.ToArray();
            }

            // Si el RDP estricto dio 5 o 6 puntos, intentar simplificar eliminando vértices casi colineales
            if (simplified.Count > 4 && simplified.Count <= 8)
            {
                while (simplified.Count > 4)
                {
                    int minIdx = -1;
                    float minTriangleArea = float.MaxValue;

                    for (int i = 0; i < simplified.Count; i++)
                    {
                        Vector2 prev = simplified[(i + simplified.Count - 1) % simplified.Count];
                        Vector2 cur = simplified[i];
                        Vector2 next = simplified[(i + 1) % simplified.Count];

                        float area = Mathf.Abs((prev.x * (cur.y - next.y) + cur.x * (next.y - prev.y) + next.x * (prev.y - cur.y)) * 0.5f);
                        if (area < minTriangleArea)
                        {
                            minTriangleArea = area;
                            minIdx = i;
                        }
                    }

                    if (minIdx != -1)
                    {
                        simplified.RemoveAt(minIdx);
                    }
                    else break;
                }

                if (simplified.Count == 4) return simplified.ToArray();
            }

            return null;
        }

        private List<Vector2> RamerDouglasPeucker(List<Vector2> pts, float epsilon)
        {
            if (pts.Count < 3) return new List<Vector2>(pts);

            // Encontrar punto con mayor distancia entre inicio y fin
            int maxIdx = 0;
            float maxDist = 0;
            Vector2 p1 = pts[0];
            Vector2 p2 = pts[pts.Count - 1];

            for (int i = 1; i < pts.Count - 1; i++)
            {
                float d = PerpendicularDistance(pts[i], p1, p2);
                if (d > maxDist)
                {
                    maxDist = d;
                    maxIdx = i;
                }
            }

            List<Vector2> res = new List<Vector2>();
            if (maxDist > epsilon)
            {
                var left = RamerDouglasPeucker(pts.GetRange(0, maxIdx + 1), epsilon);
                var right = RamerDouglasPeucker(pts.GetRange(maxIdx, pts.Count - maxIdx), epsilon);

                res.AddRange(left);
                res.RemoveAt(res.Count - 1);
                res.AddRange(right);
            }
            else
            {
                res.Add(p1);
                res.Add(p2);
            }

            return res;
        }

        private float PerpendicularDistance(Vector2 pt, Vector2 lineStart, Vector2 lineEnd)
        {
            float num = Mathf.Abs((lineEnd.y - lineStart.y) * pt.x - (lineEnd.x - lineStart.x) * pt.y + lineEnd.x * lineStart.y - lineEnd.y * lineStart.x);
            float den = Vector2.Distance(lineStart, lineEnd);
            return den < 1e-5f ? Vector2.Distance(pt, lineStart) : num / den;
        }

        private Vector2[] OrderCornersClockwise(Vector2[] pts)
        {
            if (pts.Length != 4) return null;

            // Calcular área con signo (Shoelace) para comprobar convexidad y orientación
            float area = 0;
            for (int i = 0; i < 4; i++)
            {
                Vector2 p1 = pts[i];
                Vector2 p2 = pts[(i + 1) % 4];
                area += (p1.x * p2.y - p2.x * p1.y);
            }

            if (Mathf.Abs(area) < 50f) return null; // Demasiado pequeño o degenerado

            Vector2[] res = new Vector2[4];
            if (area < 0)
            {
                // Horario
                Array.Copy(pts, res, 4);
            }
            else
            {
                // Antihorario => Invertir a horario
                res[0] = pts[0];
                res[1] = pts[3];
                res[2] = pts[2];
                res[3] = pts[1];
            }

            return res;
        }

        private bool SampleAndDecode(Vector2[] corners, ArUcoDictionaryType dict, int targetId, int totalCells, int gridSize, out int rotSteps, out int hamming)
        {
            rotSteps = 0;
            hamming = int.MaxValue;

            // Mapeo bilineal / homografía de cuadrícula unitaria (totalCells x totalCells)
            // Verificar celda de borde negro perimetral
            for (int r = 0; r < totalCells; r++)
            {
                for (int c = 0; c < totalCells; c++)
                {
                    bool isBorder = (r == 0 || r == totalCells - 1 || c == 0 || c == totalCells - 1);
                    if (isBorder)
                    {
                        float u = (c + 0.5f) / totalCells;
                        float v = (r + 0.5f) / totalCells;
                        Vector2 imgPt = BilinearInterpolate(corners, u, v);

                        if (imgPt.x < 0 || imgPt.x >= width || imgPt.y < 0 || imgPt.y >= height)
                            return false;

                        // Si el borde es blanco (> 127) => descarta inmediatamente
                        if (threshBuffer[(int)imgPt.y * width + (int)imgPt.x] > 127)
                        {
                            return false;
                        }
                    }
                }
            }

            // Extraer bits internos (gridSize x gridSize)
            bool[,] bits = new bool[gridSize, gridSize];
            for (int r = 0; r < gridSize; r++)
            {
                for (int c = 0; c < gridSize; c++)
                {
                    float u = (c + 1 + 0.5f) / totalCells;
                    float v = (r + 1 + 0.5f) / totalCells;
                    Vector2 imgPt = BilinearInterpolate(corners, u, v);

                    if (imgPt.x >= 0 && imgPt.x < width && imgPt.y >= 0 && imgPt.y < height)
                    {
                        bits[r, c] = threshBuffer[(int)imgPt.y * width + (int)imgPt.x] > 127;
                    }
                }
            }

            return ArUcoDictionary.Identify(bits, dict, targetId, out rotSteps, out hamming);
        }

        private Vector2 BilinearInterpolate(Vector2[] corners, float u, float v)
        {
            // corners: [0]=TL, [1]=TR, [2]=BR, [3]=BL
            Vector2 top = Vector2.Lerp(corners[0], corners[1], u);
            Vector2 bot = Vector2.Lerp(corners[3], corners[2], u);
            return Vector2.Lerp(top, bot, v);
        }

        private Vector2[] CanonicalizeCorners(Vector2[] corners, int rotSteps)
        {
            Vector2[] res = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                int srcIdx = (i + 4 - rotSteps) % 4;
                res[i] = corners[srcIdx];
            }
            return res;
        }
    }
}
