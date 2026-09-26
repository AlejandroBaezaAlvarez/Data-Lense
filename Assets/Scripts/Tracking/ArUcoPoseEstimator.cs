using System;
using UnityEngine;

namespace DataLense.Tracking
{
    public static class ArUcoPoseEstimator
    {
        /// <summary>
        /// Estima la pose 3D (posición y rotación relativas a la cámara) de un marcador cuadrado planar.
        /// </summary>
        /// <param name="corners">4 esquinas 2D en orden: Top-Left, Top-Right, Bottom-Right, Bottom-Left en espacio imagen (píxeles)</param>
        /// <param name="markerSizeMeters">Tamaño físico del lado del marcador en metros (ej. 0.15m)</param>
        /// <param name="fx">Distancia focal en X en píxeles</param>
        /// <param name="fy">Distancia focal en Y en píxeles</param>
        /// <param name="cx">Centro óptico en X (píxeles)</param>
        /// <param name="cy">Centro óptico en Y (píxeles)</param>
        /// <param name="cameraTransform">Transform de la cámara de Unity para llevar la pose a espacio de mundo</param>
        /// <param name="outPosition">Posición estimada en coordenadas de Unity (World Space)</param>
        /// <param name="outRotation">Rotación estimada en coordenadas de Unity (World Space)</param>
        /// <returns>True si la pose fue estimada exitosamente</returns>
        public static bool EstimatePose(
            Vector2[] corners,
            float markerSizeMeters,
            float fx, float fy, float cx, float cy,
            Transform cameraTransform,
            out Vector3 outPosition,
            out Quaternion outRotation)
        {
            outPosition = Vector3.zero;
            outRotation = Quaternion.identity;

            if (corners == null || corners.Length != 4)
                return false;

            if (fx <= 0 || fy <= 0 || markerSizeMeters <= 0)
                return false;

            // 1. Normalizar esquinas de imagen restando centro óptico y dividiendo por focales
            // Imagen estándar (CV): origen arriba-izquierda, X hacia la derecha, Y hacia abajo.
            Vector2[] normCorners = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                normCorners[i] = new Vector2(
                    (corners[i].x - cx) / fx,
                    (corners[i].y - cy) / fy
                );
            }

            // 2. Coordenadas 2D del objeto en el plano del marcador (Z = 0)
            // Centrado en el origen del marcador:
            // Esquina 0 (Top-Left):     (-s/2,  s/2)
            // Esquina 1 (Top-Right):    ( s/2,  s/2)
            // Esquina 2 (Bottom-Right): ( s/2, -s/2)
            // Esquina 3 (Bottom-Left):  (-s/2, -s/2)
            float s = markerSizeMeters;
            float halfS = s * 0.5f;
            Vector2[] objPts = new Vector2[]
            {
                new Vector2(-halfS,  halfS),
                new Vector2( halfS,  halfS),
                new Vector2( halfS, -halfS),
                new Vector2(-halfS, -halfS)
            };

            // 3. Calcular matriz de homografía H (3x3) mapeando objPts -> normCorners
            // H * [X, Y, 1]^T ~ [u_norm, v_norm, 1]^T
            float[,] H = ComputeHomography(objPts, normCorners);
            if (H == null) return false;

            // 4. Descomponer la homografía para obtener columnas de rotación r1, r2, r3 y traslación t
            // Las columnas de H corresponden a [r1, r2, t] con un factor de escala lambda.
            Vector3 h1 = new Vector3(H[0, 0], H[1, 0], H[2, 0]);
            Vector3 h2 = new Vector3(H[0, 1], H[1, 1], H[2, 1]);
            Vector3 h3 = new Vector3(H[0, 2], H[1, 2], H[2, 2]);

            float norm1 = h1.magnitude;
            float norm2 = h2.magnitude;
            if (norm1 < 1e-6f || norm2 < 1e-6f) return false;

            float lambda = 2.0f / (norm1 + norm2);
            if (h3.z < 0) lambda = -lambda; // El marcador debe estar enfrente de la cámara (Z > 0)

            Vector3 r1 = h1 * lambda;
            Vector3 r2 = h2 * lambda;
            Vector3 t_cv = h3 * lambda; // Vector de traslación en espacio cámara CV (X der, Y abajo, Z adelante)

            // Ortonormalizar r1 y r2 para obtener base ortonormal 3D
            Vector3 r3 = Vector3.Cross(r1, r2).normalized;
            r1 = r1.normalized;
            r2 = Vector3.Cross(r3, r1).normalized;

            // Matriz de rotación en espacio cámara OpenCV (3x3)
            // Filas: [r1.x, r2.x, r3.x]
            //        [r1.y, r2.y, r3.y]
            //        [r1.z, r2.z, r3.z]
            // 5. Conversión de coordenadas de Cámara OpenCV a Coordenadas Cámara Unity:
            // En OpenCV: X derecha, Y abajo, Z adelante (hacia afuera de la cámara)
            // En Unity:  X derecha, Y arriba, Z adelante (hacia afuera de la cámara)
            // Por tanto:
            // Posición Unity local: X_unity = t_cv.x, Y_unity = -t_cv.y, Z_unity = t_cv.z
            Vector3 localPosUnity = new Vector3(t_cv.x, -t_cv.y, t_cv.z);

            // Matriz de rotación en Unity local:
            // Invertir filas Y y columnas según la orientación:
            Vector3 unityForward = new Vector3(r3.x, -r3.y, r3.z);
            Vector3 unityUp = new Vector3(r2.x, -r2.y, r2.z);

            Quaternion localRotUnity = Quaternion.LookRotation(unityForward, unityUp);

            // 6. Si se dispone de la cámara de Unity, transformar de espacio local de cámara a espacio de mundo (World Space)
            if (cameraTransform != null)
            {
                outPosition = cameraTransform.TransformPoint(localPosUnity);
                outRotation = cameraTransform.rotation * localRotUnity;
            }
            else
            {
                outPosition = localPosUnity;
                outRotation = localRotUnity;
            }

            return true;
        }

        private static float[,] ComputeHomography(Vector2[] src, Vector2[] dst)
        {
            // Resolver sistema lineal A * h = 0 usando DLT con 4 puntos
            // Para cada punto:
            // -X, -Y, -1,  0,  0,  0, uX, uY, u
            //  0,  0,  0, -X, -Y, -1, vX, vY, v
            double[,] A = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double X = src[i].x;
                double Y = src[i].y;
                double u = dst[i].x;
                double v = dst[i].y;

                A[2 * i, 0] = -X;
                A[2 * i, 1] = -Y;
                A[2 * i, 2] = -1.0;
                A[2 * i, 3] = 0.0;
                A[2 * i, 4] = 0.0;
                A[2 * i, 5] = 0.0;
                A[2 * i, 6] = u * X;
                A[2 * i, 7] = u * Y;
                A[2 * i, 8] = u;

                A[2 * i + 1, 0] = 0.0;
                A[2 * i + 1, 1] = 0.0;
                A[2 * i + 1, 2] = 0.0;
                A[2 * i + 1, 3] = -X;
                A[2 * i + 1, 4] = -Y;
                A[2 * i + 1, 5] = -1.0;
                A[2 * i + 1, 6] = v * X;
                A[2 * i + 1, 7] = v * Y;
                A[2 * i + 1, 8] = v;
            }

            double[] h = SolveHomogeneousSVD(A, 8, 9);
            if (h == null) return null;

            float[,] H = new float[3, 3];
            H[0, 0] = (float)h[0]; H[0, 1] = (float)h[1]; H[0, 2] = (float)h[2];
            H[1, 0] = (float)h[3]; H[1, 1] = (float)h[4]; H[1, 2] = (float)h[5];
            H[2, 0] = (float)h[6]; H[2, 1] = (float)h[7]; H[2, 2] = (float)h[8];

            return H;
        }

        /// <summary>
        /// Resuelve A * x = 0 encontrando el autovector correspondiente al menor autovalor de A^T * A.
        /// </summary>
        private static double[] SolveHomogeneousSVD(double[,] A, int rows, int cols)
        {
            // Construir matriz ATA (9x9)
            double[,] ATA = new double[cols, cols];
            for (int i = 0; i < cols; i++)
            {
                for (int j = 0; j < cols; j++)
                {
                    double sum = 0.0;
                    for (int k = 0; k < rows; k++)
                    {
                        sum += A[k, i] * A[k, j];
                    }
                    ATA[i, j] = sum;
                }
            }

            // Hallar el menor autovector de ATA usando iteración inversa / método de Jacobi simplificado
            return FindSmallestEigenvector(ATA, cols);
        }

        private static double[] FindSmallestEigenvector(double[,] matrix, int n)
        {
            // Algoritmo de rotaciones de Jacobi para diagonalización simétrica
            double[,] V = new double[n, n];
            double[,] D = new double[n, n];

            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    D[i, j] = matrix[i, j];
                    V[i, j] = (i == j) ? 1.0 : 0.0;
                }
            }

            for (int iter = 0; iter < 50; iter++)
            {
                // Encontrar el mayor elemento fuera de la diagonal
                int p = 0, q = 1;
                double maxVal = Math.Abs(D[0, 1]);
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        if (Math.Abs(D[i, j]) > maxVal)
                        {
                            maxVal = Math.Abs(D[i, j]);
                            p = i;
                            q = j;
                        }
                    }
                }

                if (maxVal < 1e-10) break;

                double theta = (D[q, q] - D[p, p]) / (2.0 * D[p, q]);
                double t = 1.0 / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1.0));
                if (theta < 0.0) t = -t;

                double c = 1.0 / Math.Sqrt(t * t + 1.0);
                double s = t * c;
                double tau = s / (1.0 + c);

                double d_pp = D[p, p];
                double d_qq = D[q, q];
                double d_pq = D[p, q];

                D[p, p] = d_pp - t * d_pq;
                D[q, q] = d_qq + t * d_pq;
                D[p, q] = 0.0;
                D[q, p] = 0.0;

                for (int i = 0; i < n; i++)
                {
                    if (i != p && i != q)
                    {
                        double d_ip = D[i, p];
                        double d_iq = D[i, q];
                        D[i, p] = d_ip - s * (d_iq + tau * d_ip);
                        D[p, i] = D[i, p];
                        D[i, q] = d_iq + s * (d_ip - tau * d_iq);
                        D[q, i] = D[i, q];
                    }

                    double v_ip = V[i, p];
                    double v_iq = V[i, q];
                    V[i, p] = c * v_ip - s * v_iq;
                    V[i, q] = s * v_ip + c * v_iq;
                }
            }

            // Encontrar el menor autovalor en la diagonal de D
            int minIdx = 0;
            double minEigenval = D[0, 0];
            for (int i = 1; i < n; i++)
            {
                if (D[i, i] < minEigenval)
                {
                    minEigenval = D[i, i];
                    minIdx = i;
                }
            }

            double[] result = new double[n];
            for (int i = 0; i < n; i++)
            {
                result[i] = V[i, minIdx];
            }
            return result;
        }
    }
}
