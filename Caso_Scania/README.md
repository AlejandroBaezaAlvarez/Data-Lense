# Caso Scania: mantenimiento predictivo con coste

Esta carpeta contiene el material del caso de uso real del TFM (apartados 4.15 a 4.19 y Anexo IV): decidir qué camiones conviene revisar en el taller a partir de las lecturas de sus sensores, teniendo en cuenta que dejar pasar una avería cuesta 50 veces más que una revisión innecesaria (10 frente a 500 unidades, según el reto de Scania).

## Contenido

| Fichero | Qué es |
|---|---|
| `scania_aps_MVP.csv` | 6.375 camiones y 15 sensores del dataset *APS Failure at Scania Trucks* (Scania CV AB, 2016; UCI Machine Learning Repository; CC BY 4.0), convertido a CSV estándar sin modificar ningún valor |
| `scania_coste_analisis.py` | Script que reproduce los recuentos, las correlaciones, el coste de los seis árboles, la réplica con SMOTE, el ajuste del umbral y el coste por cada 1.000 camiones |
| `Estudio_mantenimiento_predictivo_Scania.docx` | Versión extendida del caso, con todas las capturas de DataLens AR y el detalle de los seis árboles |

## Cómo repetirlo

En Python, desde esta carpeta:

```bash
pip install pandas numpy scikit-learn imbalanced-learn
python scania_coste_analisis.py scania_aps_MVP.csv
```

En DataLens AR:

1. Cargar `scania_aps_MVP.csv` con *Normalize* y *One-Hot* desactivados, `target_aps_failure` como objetivo e imputación automática, y revisar el *Processing summary*.
2. *Outliers* → `ci_000` → *Analyze*, con *Log scale* activado y `target_aps_failure` añadido con *Configure Labels*.
3. *Correlations* → `ci_000, ah_000, bb_000, an_000, bh_000, dn_000, aq_000, ck_000, ap_000, by_000` → *Analyze*.
4. *Network Correlations* con las mismas columnas más `target_aps_failure`, con el umbral en 0,95 y en 0,70.
5. *Decision Tree* → `target_aps_failure`; `ci_000, bb_000, bh_000, ck_000, by_000`; profundidades 2, 3 y 4, primero con *Imbalance: None* y después con *Imbalance: SMOTE*.

## Resultados principales

- El mejor árbol (SMOTE, profundidad 3) cuesta 8.070 unidades en los 1.255 camiones de validación, frente a 9.900 si se revisan todos.
- La réplica en Python da 9.530, y ajustando el umbral de decisión (0,036) baja a 4.750.
- Estimado para una flota con un 2 % de averías, el árbol cuesta unas 1.130 unidades por cada 1.000 camiones, frente a 9.800 si se revisan todos.
