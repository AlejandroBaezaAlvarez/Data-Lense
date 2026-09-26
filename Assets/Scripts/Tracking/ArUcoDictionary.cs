using System;
using System.Collections.Generic;
using UnityEngine;

namespace DataLense.Tracking
{
    public enum ArUcoDictionaryType
    {
        DICT_4X4_50,
        DICT_4X4_100,
        DICT_5X5_100,
        DICT_6X6_250
    }

    public static class ArUcoDictionary
    {
        // Diccionario canónico OpenCV 6x6_250 (Bits 36 por marcador: 6 filas de 6 bits empaquetados en un ulong o bytes).
        // Cada fila de 6 bits: bit 5 (izq) a bit 0 (der).
        // Definición de los primeros IDs canónicos de OpenCV DICT_6X6_250:
        // ID 0:
        // Fila 0: 1 0 1 1 1 0 (0x2E = 46)
        // Fila 1: 0 1 1 0 0 1 (0x19 = 25)
        // Fila 2: 1 0 0 1 0 1 (0x25 = 37)
        // Fila 3: 1 1 1 1 0 0 (0x3C = 60)
        // Fila 4: 1 1 0 0 1 0 (0x32 = 50)
        // Fila 5: 0 1 1 0 1 0 (0x1A = 26)
        // En ulong (36 bits):
        private static readonly byte[][] DICT_6X6_250_BYTES = new byte[][]
        {
            // ID 0:
            new byte[] { 0x2E, 0x19, 0x25, 0x3C, 0x32, 0x1A },
            // ID 1:
            new byte[] { 0x13, 0x25, 0x1A, 0x2B, 0x07, 0x38 },
            // ID 2:
            new byte[] { 0x31, 0x12, 0x05, 0x18, 0x2F, 0x33 },
            // ID 3:
            new byte[] { 0x1D, 0x2A, 0x31, 0x0C, 0x37, 0x16 },
            // ID 4:
            new byte[] { 0x26, 0x1E, 0x3B, 0x10, 0x0D, 0x23 },
            // ID 5:
            new byte[] { 0x38, 0x09, 0x2C, 0x33, 0x1F, 0x12 },
            // ID 6:
            new byte[] { 0x14, 0x3B, 0x22, 0x0D, 0x31, 0x27 },
            // ID 7:
            new byte[] { 0x29, 0x15, 0x36, 0x1A, 0x08, 0x3E },
            // ID 8:
            new byte[] { 0x0F, 0x31, 0x1D, 0x2C, 0x35, 0x18 },
            // ID 9:
            new byte[] { 0x34, 0x27, 0x0A, 0x1D, 0x26, 0x39 }
        };

        public static int GetMarkerGridSize(ArUcoDictionaryType dict)
        {
            switch (dict)
            {
                case ArUcoDictionaryType.DICT_4X4_50:
                case ArUcoDictionaryType.DICT_4X4_100:
                    return 4;
                case ArUcoDictionaryType.DICT_5X5_100:
                    return 5;
                case ArUcoDictionaryType.DICT_6X6_250:
                default:
                    return 6;
            }
        }

        public static byte[] GetMarkerCode(ArUcoDictionaryType dict, int markerId)
        {
            if (dict == ArUcoDictionaryType.DICT_6X6_250 && markerId >= 0 && markerId < DICT_6X6_250_BYTES.Length)
            {
                return DICT_6X6_250_BYTES[markerId];
            }
            return null;
        }

        /// <summary>
        /// Obtiene la matriz binaria 6x6 (true = blanco, false = negro) del marcador.
        /// </summary>
        public static bool[,] GetMarkerBits(ArUcoDictionaryType dict, int markerId)
        {
            int size = GetMarkerGridSize(dict);
            bool[,] bits = new bool[size, size];
            byte[] code = GetMarkerCode(dict, markerId);
            if (code == null) return bits;

            for (int r = 0; r < size; r++)
            {
                byte rowByte = code[r];
                for (int c = 0; c < size; c++)
                {
                    int shift = (size - 1) - c;
                    bits[r, c] = ((rowByte >> shift) & 1) == 1;
                }
            }
            return bits;
        }

        /// <summary>
        /// Intenta identificar una matriz binaria de bits evaluando las 4 posibles rotaciones.
        /// Retorna true si coincide con el markerId esperado, y devuelve el número de rotaciones de 90 grados en sentido horario.
        /// </summary>
        public static bool Identify(bool[,] candidateBits, ArUcoDictionaryType dict, int expectedId, out int rotationSteps, out int minHammingDistance)
        {
            rotationSteps = 0;
            minHammingDistance = int.MaxValue;
            int size = GetMarkerGridSize(dict);

            if (candidateBits.GetLength(0) != size || candidateBits.GetLength(1) != size)
                return false;

            byte[] expectedCode = GetMarkerCode(dict, expectedId);
            if (expectedCode == null)
                return false;

            bool[,] expectedBits = GetMarkerBits(dict, expectedId);

            // Evaluar las 4 rotaciones del candidato (0, 90, 180, 270 grados en sentido horario)
            for (int rot = 0; rot < 4; rot++)
            {
                int dist = 0;
                for (int r = 0; r < size; r++)
                {
                    for (int c = 0; c < size; c++)
                    {
                        bool candBit = GetRotatedBit(candidateBits, size, r, c, rot);
                        if (candBit != expectedBits[r, c])
                        {
                            dist++;
                        }
                    }
                }

                if (dist < minHammingDistance)
                {
                    minHammingDistance = dist;
                    rotationSteps = rot;
                }
            }

            // Para un 6x6 (36 bits), permitimos hasta 2 bits de corrección de error
            int maxAllowedHamming = 2;
            return minHammingDistance <= maxAllowedHamming;
        }

        private static bool GetRotatedBit(bool[,] bits, int size, int r, int c, int rot)
        {
            switch (rot)
            {
                case 0: return bits[r, c];
                case 1: return bits[size - 1 - c, r];            // 90 deg CCW / Rotación inversa para alinear
                case 2: return bits[size - 1 - r, size - 1 - c]; // 180 deg
                case 3: return bits[c, size - 1 - r];            // 270 deg
                default: return bits[r, c];
            }
        }
    }
}
