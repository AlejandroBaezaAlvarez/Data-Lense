# -*- coding: utf-8 -*-
"""
Mantenimiento predictivo con coste - dataset APS de Scania (scania_aps_MVP.csv)
TFM DataLens AR - EAE Business School

Reproduce en Python el análisis de costes del estudio:
  1. Perfil del dataset y duplicados (ignorando truck_id).
  2. Outliers de ci_000 frente a averías.
  3. Correlaciones entre sensores y con la avería.
  4. Coste de los seis árboles de DataLens AR a partir de las métricas de su cabecera.
  5. Réplica del mejor árbol (SMOTE, profundidad 3) en scikit-learn.
  6. Umbral de decisión que minimiza el coste.
  7. Coste esperado con la proporción real de averías (~2%).

Coste (reto industrial IDA 2016 de Scania): 10 por cada camión sano revisado sin
necesidad (falso positivo) y 500 por cada avería no detectada (falso negativo).

Uso:  python scania_coste_analisis.py [ruta/scania_aps_MVP.csv]
Requiere: pandas, numpy, scikit-learn, imbalanced-learn
"""
import sys
import json

import numpy as np
import pandas as pd
from imblearn.over_sampling import SMOTE
from imblearn.pipeline import Pipeline
from sklearn.model_selection import StratifiedKFold, cross_val_predict, train_test_split
from sklearn.tree import DecisionTreeClassifier

COSTE_FP, COSTE_FN = 10, 500
SENSORES = ["ci_000", "ah_000", "bb_000", "an_000", "bh_000", "dn_000", "aq_000", "ck_000", "ap_000", "by_000"]
PREDICTORAS = ["ci_000", "bb_000", "bh_000", "ck_000", "by_000"]
SEMILLA = 42


def coste(fp, fn):
    return COSTE_FP * fp + COSTE_FN * fn


def coste_por_1000(tpr, fpr, prevalencia):
    """Coste esperado por cada 1.000 camiones con una proporción de averías dada."""
    averias, sanos = 1000 * prevalencia, 1000 * (1 - prevalencia)
    return COSTE_FN * averias * (1 - tpr) + COSTE_FP * sanos * fpr


def matriz_desde_cabecera(recall, bal_acc, acc, positivos, negativos):
    """Reconstruye TP, FN, TN y FP a partir de las métricas redondeadas que muestra
    la cabecera del árbol de DataLens AR (recall de la clase 1, exactitud equilibrada
    y exactitud de validación). Devuelve la combinación entera que mejor las reproduce."""
    mejor = None
    for tp in range(positivos + 1):
        for tn in range(negativos + 1):
            r1 = tp / positivos
            r0 = tn / negativos
            err = (abs(round(100 * r1, 1) - recall) + abs(round(100 * (r1 + r0) / 2, 1) - bal_acc)
                   + abs(round(100 * (tp + tn) / (positivos + negativos), 1) - acc))
            if mejor is None or err < mejor[0]:
                mejor = (err, tp, tn)
    _, tp, tn = mejor
    return tp, positivos - tp, tn, negativos - tn


def main(ruta):
    res = {}
    df = pd.read_csv(ruta)
    sin_id = [c for c in df.columns if c != "truck_id"]
    d = df.drop_duplicates(subset=sin_id).reset_index(drop=True)
    copias = df[df.duplicated(subset=sin_id)]
    res["filas"] = {"original": len(df), "sin_duplicados": len(d), "copias": len(copias),
                    "copias_averia": int(copias.target_aps_failure.sum())}
    res["clases"] = {"averias": int(d.target_aps_failure.sum()), "sanos": int((1 - d.target_aps_failure).sum()),
                     "porcentaje_averias": round(100 * d.target_aps_failure.mean(), 1)}

    # Outliers de ci_000 (regla IQR) frente a averías
    x = d.ci_000.dropna()
    q1, q3 = x.quantile([0.25, 0.75])
    valla = q3 + 1.5 * (q3 - q1)
    es_outlier = d.ci_000 > valla
    res["ci_000"] = {"q1": float(q1), "q3": float(q3), "valla_superior": float(valla),
                     "outliers": int(es_outlier.sum()),
                     "averias_entre_outliers": int(d.loc[es_outlier, "target_aps_failure"].sum()),
                     "averias_entre_normales": int(d.loc[~es_outlier, "target_aps_failure"].sum()),
                     "normales": int((~es_outlier).sum()), "asimetria": round(float(x.skew()), 2)}

    # Correlaciones
    c = d[SENSORES + ["target_aps_failure"]].corr()
    res["correlacion_con_averia"] = c["target_aps_failure"].drop("target_aps_failure").round(3).to_dict()
    pares = lambda u: [(a, b, round(c.loc[a, b], 3)) for i, a in enumerate(c.columns) for b in c.columns[i + 1:]
                       if abs(c.loc[a, b]) > u]
    res["enlaces_095"] = pares(0.95)
    res["n_enlaces_070"] = len(pares(0.70))
    res["n_enlaces_070_con_averia"] = len([p for p in pares(0.70) if "target_aps_failure" in p[:2]])

    # Coste de los árboles de DataLens AR (validación: 1.255 camiones)
    pos, neg = 265, 990   # de la cabecera: train 5.020 = 3.962 sanos + 1.058 averías (SMOTE 7.924 = 2 × 3.962)
    cabeceras = {  # (rebalanceo, profundidad pedida): (exactitud validación, exactitud equilibrada, recall)
        ("Ninguno", 2): (94.6, 93.7, 92.1), ("Ninguno", 3): (94.3, 91.3, 86.0), ("Ninguno", 4): (94.5, 92.1, 87.9),
        ("SMOTE", 2): (94.0, 93.9, 93.6), ("SMOTE", 3): (94.3, 94.3, 94.3), ("SMOTE", 4): (94.6, 94.2, 93.6),
    }
    arboles = []
    for (reb, prof), (acc, bal, rec) in cabeceras.items():
        tp, fn, tn, fp = matriz_desde_cabecera(rec, bal, acc, pos, neg)
        arboles.append({"rebalanceo": reb, "profundidad": prof, "TP": tp, "FN": fn, "TN": tn, "FP": fp,
                        "coste": coste(fp, fn),
                        "coste_1000_2pct": round(coste_por_1000(tp / pos, fp / neg, 0.02))})
    res["arboles_datalens"] = arboles
    res["referencias_validacion"] = {"revisar_todos": coste(neg, 0), "no_revisar": coste(0, pos)}

    # Réplica en Python del mejor árbol: SMOTE + árbol de profundidad 3
    y = d.target_aps_failure.values
    Xtr, Xva, ytr, yva = train_test_split(d[PREDICTORAS], y, test_size=0.2, stratify=y, random_state=SEMILLA)
    mediana = Xtr.median()
    Xtr, Xva = Xtr.fillna(mediana), Xva.fillna(mediana)
    modelo = Pipeline([("smote", SMOTE(random_state=SEMILLA)),
                       ("arbol", DecisionTreeClassifier(max_depth=3, random_state=SEMILLA))]).fit(Xtr, ytr)
    p = modelo.predict_proba(Xva)[:, 1]
    P, N = int(yva.sum()), int((1 - yva).sum())

    def evaluar(umbral):
        pred = (p >= umbral).astype(int)
        fp = int(((pred == 1) & (yva == 0)).sum())
        fn = int(((pred == 0) & (yva == 1)).sum())
        return {"umbral": round(float(umbral), 3), "FP": fp, "FN": fn, "coste": coste(fp, fn),
                "recall": round(1 - fn / P, 3), "tasa_falsas_alarmas": round(fp / N, 3)}

    res["python_umbral_05"] = evaluar(0.5)

    # Umbral elegido con predicciones fuera de muestra del entrenamiento (validación cruzada de 5 particiones)
    oof = cross_val_predict(modelo, Xtr, ytr, cv=StratifiedKFold(5, shuffle=True, random_state=SEMILLA),
                            method="predict_proba")[:, 1]
    candidatos = np.unique(np.r_[oof, 0.0, 1.01])

    def coste_oof(umbral, prevalencia):
        pred = (oof >= umbral).astype(int)
        tpr = ((pred == 1) & (ytr == 1)).sum() / ytr.sum()
        fpr = ((pred == 1) & (ytr == 0)).sum() / (1 - ytr).sum()
        return coste_por_1000(tpr, fpr, prevalencia)

    prev_muestra = ytr.mean()
    res["python_umbral_optimo_muestra"] = evaluar(min(candidatos, key=lambda u: coste_oof(u, prev_muestra)))
    res["python_umbral_optimo_2pct"] = evaluar(min(candidatos, key=lambda u: coste_oof(u, 0.02)))

    # Coste por 1.000 camiones con la proporción de la muestra (21,1%) y con la real (2%)
    tabla = {}
    for nombre, prev in (("muestra_21pct", round(float(prev_muestra), 3)), ("real_2pct", 0.02)):
        fila = {"no_revisar": round(coste_por_1000(0, 0, prev)), "revisar_todos": round(coste_por_1000(1, 1, prev))}
        for clave in ("python_umbral_05", "python_umbral_optimo_muestra", "python_umbral_optimo_2pct"):
            r = res[clave]
            fila[clave] = round(coste_por_1000(r["recall"], r["tasa_falsas_alarmas"], prev))
        best = min(res["arboles_datalens"], key=lambda a: a["coste"])
        fila["datalens_smote_3"] = round(coste_por_1000(best["TP"] / pos, best["FP"] / neg, prev))
        tabla[nombre] = fila
    res["coste_por_1000"] = tabla
    res["curva_umbral"] = [evaluar(u) for u in np.unique(np.r_[p, 0.0, 1.0])]
    return res


if __name__ == "__main__":
    ruta = sys.argv[1] if len(sys.argv) > 1 else "scania_aps_MVP.csv"
    resultados = main(ruta)
    print(json.dumps(resultados, indent=2, ensure_ascii=False, default=float))
