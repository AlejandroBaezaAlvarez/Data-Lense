using System;
using System.Linq;

public static class KMeansClustering
{
    public static int[] Cluster(double[][] points, int k, int maxIterations = 100, int seed = 42, int restarts = 5)
    {
        int n = points.Length;
        if (n == 0) return new int[0];
        if (points[0] == null) return new int[n];
        int d = points[0].Length;

        // Clamp K: no puede haber mas clusters que puntos.
        k = Math.Max(1, Math.Min(k, n));

        // Normalizar cada columna (media 0, desviacion 1) � si no lo haces, la columna
        // con n�meros m�s grandes domina la distancia y las dem�s no pintan nada.
        double[] mean = new double[d];
        double[] std = new double[d];
        for (int j = 0; j < d; j++)
        {
            mean[j] = points.Average(p => p[j]);
            double variance = points.Average(p => Math.Pow(p[j] - mean[j], 2));
            std[j] = Math.Sqrt(variance);
            if (std[j] < 1e-9) std[j] = 1;
        }

        double[][] normalized = new double[n][];
        for (int i = 0; i < n; i++)
        {
            normalized[i] = new double[d];
            for (int j = 0; j < d; j++)
                normalized[i][j] = (points[i][j] - mean[j]) / std[j];
        }

        // K-Means++ (Arthur and Vassilvitskii, 2007). What ran here before was Forgy:
        // k points drawn uniformly as the initial centres. On a file with one dense
        // region that keeps landing every seed inside it, and Lloyd then converges
        // having split the dense blob into k pieces while everything outside it falls
        // into whichever piece is nearest -- the groups a reader can see are exactly
        // the ones it fails to find. K-Means++ spreads the seeds by construction.
        //
        // Lloyd only ever reaches a local optimum, and which one depends entirely on
        // the seeding, so several independent restarts run and the one with the
        // lowest inertia wins. K-Means++ makes a bad draw unlikely, not impossible.
        int runs = Math.Max(1, restarts);
        int[] best = new int[n];
        double bestInertia = double.MaxValue;
        for (int r = 0; r < runs; r++)
        {
            // Scattered seeds, not consecutive: Random(42), Random(43)... open with
            // correlated draws, which is the opposite of what a restart is for.
            var rand = new Random(seed + r * 7919);
            double[][] centroids = KMeansPlusPlusInit(normalized, k, rand);
            int[] assignment = LloydRefine(normalized, centroids, k, maxIterations, rand, out double inertia);
            if (r == 0 || inertia < bestInertia)
            {
                bestInertia = inertia;
                best = assignment;
            }
        }
        return best;
    }

    /// <summary>
    /// K-Means++ seeding: the first centre is uniform, and every later one is drawn
    /// with probability proportional to its squared distance to the nearest centre
    /// already chosen, so a point far from everything picked so far is the likeliest
    /// next seed.
    /// </summary>
    private static double[][] KMeansPlusPlusInit(double[][] pts, int k, Random rand)
    {
        int n = pts.Length;
        var centroids = new double[k][];
        centroids[0] = (double[])pts[rand.Next(n)].Clone();

        // Distance to the nearest centre chosen so far, carried forward instead of
        // rescanned: only the new centre can shorten it, so one pass per centre is
        // enough and the whole seeding stays O(k*n*d).
        var d2 = new double[n];
        for (int i = 0; i < n; i++) d2[i] = SqDistance(pts[i], centroids[0]);

        for (int c = 1; c < k; c++)
        {
            double total = 0.0;
            for (int i = 0; i < n; i++) total += d2[i];

            int pick;
            if (total <= 1e-12)
            {
                // Every point left sits exactly on a centre already chosen: the three
                // columns hold fewer distinct combinations than k. There is nothing to
                // weight by, so take any index and let the empty-cluster guarantee in
                // LloydRefine do the rest.
                pick = rand.Next(n);
            }
            else
            {
                double target = rand.NextDouble() * total;
                double acc = 0.0;
                pick = n - 1;   // guards the case where rounding leaves acc just short
                for (int i = 0; i < n; i++)
                {
                    acc += d2[i];
                    if (acc >= target) { pick = i; break; }
                }
            }

            centroids[c] = (double[])pts[pick].Clone();
            for (int i = 0; i < n; i++)
            {
                double dist = SqDistance(pts[i], centroids[c]);
                if (dist < d2[i]) d2[i] = dist;
            }
        }
        return centroids;
    }

    /// <summary>
    /// Lloyd's iteration from a given seeding: assign every point to its nearest
    /// centre, move each centre to the mean of what it holds, repeat. Returns the
    /// assignment and its inertia, the sum of squared distances of every point to
    /// the centre of its own group, which is the quantity the restarts compare.
    /// </summary>
    private static int[] LloydRefine(double[][] pts, double[][] centroids, int k,
                                     int maxIterations, Random rand, out double inertia)
    {
        int n = pts.Length;
        int d = pts[0].Length;
        int[] assignment = new int[n];

        for (int iter = 0; iter < maxIterations; iter++)
        {
            bool changed = false;
            for (int i = 0; i < n; i++)
            {
                int best = 0;
                double bestDist = double.MaxValue;
                for (int c = 0; c < k; c++)
                {
                    double dist = SqDistance(pts[i], centroids[c]);
                    if (dist < bestDist) { bestDist = dist; best = c; }
                }
                if (assignment[i] != best) changed = true;
                assignment[i] = best;
            }
            if (!changed && iter > 0) break;

            double[][] nuevos = new double[k][];
            int[] counts = new int[k];
            for (int c = 0; c < k; c++) nuevos[c] = new double[d];
            for (int i = 0; i < n; i++)
            {
                counts[assignment[i]]++;
                for (int j = 0; j < d; j++) nuevos[assignment[i]][j] += pts[i][j];
            }
            for (int c = 0; c < k; c++)
            {
                if (counts[c] == 0)
                {
                    // Cluster vacio: reubicarlo en un punto aleatorio para mantener K grupos vivos
                    // (antes se colapsaba a [0,0,0] y ese grupo desaparecia del render).
                    int ri = rand.Next(n);
                    for (int j = 0; j < d; j++) nuevos[c][j] = pts[ri][j];
                }
                else
                {
                    for (int j = 0; j < d; j++) nuevos[c][j] /= counts[c];
                }
            }
            centroids = nuevos;
        }

        // Garantia final: si aun asi algun cluster quedo vacio, robar un punto del cluster mas grande.
        {
            int[] finalCounts = new int[k];
            for (int i = 0; i < n; i++) finalCounts[assignment[i]]++;
            for (int c = 0; c < k; c++)
            {
                if (finalCounts[c] != 0) continue;
                int biggest = 0;
                for (int o = 1; o < k; o++) if (finalCounts[o] > finalCounts[biggest]) biggest = o;
                if (finalCounts[biggest] <= 1) break;
                for (int i = 0; i < n; i++)
                {
                    if (assignment[i] == biggest)
                    {
                        assignment[i] = c;
                        finalCounts[biggest]--;
                        finalCounts[c]++;
                        break;
                    }
                }
            }
        }

        // Inertia is measured against the means of the assignment actually returned,
        // not against whatever centroids the last iteration happened to hold: a point
        // stolen just above moves a mean, and the restarts are only comparable if each
        // one reports the objective of the grouping it hands back.
        double[][] finalMeans = new double[k][];
        int[] finalN = new int[k];
        for (int c = 0; c < k; c++) finalMeans[c] = new double[d];
        for (int i = 0; i < n; i++)
        {
            finalN[assignment[i]]++;
            for (int j = 0; j < d; j++) finalMeans[assignment[i]][j] += pts[i][j];
        }
        for (int c = 0; c < k; c++)
            if (finalN[c] > 0)
                for (int j = 0; j < d; j++) finalMeans[c][j] /= finalN[c];

        inertia = 0.0;
        for (int i = 0; i < n; i++) inertia += SqDistance(pts[i], finalMeans[assignment[i]]);

        return assignment;
    }

    public static string[] DescribeClusters(double[][] points, int[] assignment, int k, string[] columnNames)
    {
        int d = columnNames.Length;
        double[,] means = new double[k, d];
        int[] counts = new int[k];

        for (int i = 0; i < points.Length; i++)
        {
            int c = assignment[i];
            counts[c]++;
            for (int j = 0; j < d; j++) means[c, j] += points[i][j];
        }
        for (int c = 0; c < k; c++)
            for (int j = 0; j < d; j++)
                if (counts[c] > 0) means[c, j] /= counts[c];

        string[,] nivel = new string[k, d];
        for (int j = 0; j < d; j++)
        {
            var orden = System.Linq.Enumerable.Range(0, k).OrderBy(c => means[c, j]).ToArray();
            for (int rank = 0; rank < k; rank++)
            {
                int c = orden[rank];
                nivel[c, j] = rank == 0 ? "low" : (rank == k - 1 ? "high" : "medium");
            }
        }

        string[] descripciones = new string[k];
        for (int c = 0; c < k; c++)
        {
            var partes = new System.Collections.Generic.List<string>();
            for (int j = 0; j < d; j++) partes.Add(columnNames[j] + " " + nivel[c, j]);
            descripciones[c] = string.Join(", ", partes);
        }
        return descripciones;
    }

    private static double SqDistance(double[] a, double[] b)
    {
        double sum = 0;
        for (int j = 0; j < a.Length; j++) sum += (a[j] - b[j]) * (a[j] - b[j]);
        return sum;
    }
}