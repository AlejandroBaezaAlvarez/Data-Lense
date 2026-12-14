# DataLens AR

DataLens AR es una aplicación de realidad aumentada que prepara un fichero de datos en bruto (CSV o JSON) y muestra el análisis como objetos 3D sobre un marcador impreso. La limpieza, la imputación, el rebalanceo y la normalización se hacen dentro de la propia aplicación, sin programar.

Este repositorio acompaña al Trabajo Final de Máster *DataLens AR* (Máster Universitario en Business Analytics y Data Strategy, EAE Business School, 2026). Contiene el proyecto de Unity, los datos y el material para repetir el benchmark frente a Orange, Python y Power BI y el caso de mantenimiento predictivo con datos de camiones Scania.

> **Estado:** es un MVP. La aplicación se ejecuta en el *Play Mode* del editor de Unity con la webcam del ordenador; no hay una versión instalable (*build*).

---

## Estructura del repositorio

```
Data-Lense/
├── Assets/  Packages/  ProjectSettings/   Proyecto de Unity: la aplicación DataLens AR
├── Benchmark/                             Comparación con Orange, Python y Power BI
│   ├── Datos/                             Los dos datasets sintéticos del benchmark
│   ├── Orange/                            Flujos de Orange (.ows)
│   ├── Python/                            Cuadernos de Google Colab y documentación de la traducción
│   └── PowerBI/                           Informe de Power BI (.pbix)
├── Caso_Scania/                           Caso de mantenimiento predictivo con camiones Scania
└── Documentacion/                         Explicación técnica detallada de la aplicación
```

Las carpetas `Benchmark/` y `Caso_Scania/` tienen su propio README con el contenido de cada fichero y cómo repetir el análisis.

## Contenido

| Ruta | Qué es | Dónde se explica en el TFM |
|---|---|---|
| `Assets/Scripts/` | Código C# de la aplicación: `DataProcessor.cs` (preparación de datos), `Main_Menu.cs` (menú y coordinación) y utilidades de interfaz | Apartado 4.9 y Anexo V |
| `Assets/Scripts/Visualizadores/` | Los trece visualizadores y `KMeansClustering.cs` | Apartado 4.7 y Anexo V |
| `Assets/Scripts/Tracking/` | Seguimiento del marcador y estabilizador de la pose | Anexo V (V.1) |
| `Assets/Scenes/SampleScene.unity` | Escena principal de la aplicación | Anexo V |
| `Assets/Target images/` | Imagen del marcador que hay que imprimir | Anexo V (V.1) |
| `Assets/StreamingAssets/Vuforia/` | Base de datos del marcador generada con Vuforia | Anexo V (V.1) |
| `Assets/CSV Examples/` | Ficheros de ejemplo que se cargan desde la aplicación | Anexo II |
| `Benchmark/Datos/` | `BenchMarkDataSet_DataProcessor.csv` y `BenchMarkDataSet_Visualization.csv` (880 y 1.000 filas) | Apartado 3.8 y Anexo II |
| `Benchmark/Orange/` | Flujos de Orange del preprocesado y de la visualización | Apartados 4.10 y 4.11 |
| `Benchmark/Python/` | `Procesamiento.ipynb`, `Visualizacion.ipynb`, `data_processor.ipynb` y la documentación de la traducción | Apartados 4.4, 4.10 y 4.11 y Anexo III |
| `Benchmark/PowerBI/` | `Pbi benchmark test.pbix` | Apartado 4.11 y Anexo III |
| `Caso_Scania/` | `scania_aps_MVP.csv`, `scania_coste_analisis.py` y la versión extendida del estudio | Apartados 4.15 a 4.19 y Anexo IV |
| `Documentacion/Explicacion_Tecnica_Data_Lense.md` | Explicación técnica detallada de la aplicación | Anexo V |

---

## Abrir el proyecto en Unity

### Requisitos

- **Unity 6.3** (versión exacta: `6000.3.13f1`), instalado desde Unity Hub.
- **Vuforia Engine 11.4.4** para Unity. No está en el repositorio (ver más abajo).
- Una **cuenta gratuita de Vuforia** para generar una *License Key* propia.
- Una **webcam** y el marcador impreso (`Assets/Target images/`).

### Por qué Vuforia no está en el repositorio

El paquete de Vuforia Engine (`com.ptc.vuforia.engine-11.4.4.tgz`) supera el límite de 100 MB por fichero de GitHub. Además, es software de PTC: su licencia permite distribuirlo como parte de una aplicación, no publicarlo suelto. Por eso cada persona debe descargarlo del portal oficial.

### Pasos

1. Clona o descarga este repositorio.
2. Entra en [developer.vuforia.com](https://developer.vuforia.com), crea una cuenta gratuita y descarga **Vuforia Engine 11.4.4 para Unity** en la sección *Downloads*. Se descarga como `add-vuforia-package-11-4-4.unitypackage`.
3. Consigue el fichero `com.ptc.vuforia.engine-11.4.4.tgz`: importa ese `.unitypackage` en un proyecto **vacío** de Unity `6000.3.13f1` y el instalador dejará el `.tgz` en la carpeta `Packages/` de ese proyecto. Cópialo a la carpeta `Packages/` de DataLens AR, junto a `manifest.json`. (Si lo importas directamente en DataLens AR, Unity no puede compilar el proyecto sin Vuforia y el instalador no llega a ejecutarse.)
4. Abre el proyecto con Unity Hub (*Add project from disk*) usando la versión `6000.3.13f1`.
5. En el portal de Vuforia, en la sección de licencias (*Plan & Licenses*), genera una *Basic License Key* gratuita. En Unity, selecciona `ARCamera` en la escena, pulsa *Open Vuforia Engine configuration* en el Inspector y pega la clave en *App License Key*.
6. Abre `Assets/Scenes/SampleScene.unity` y pulsa **Play**. Unity usará la webcam del ordenador.

> No subas tu *License Key* al repositorio. El fichero `Assets/Resources/VuforiaConfiguration.asset` se publica con la clave vacía.

### Usar la aplicación

1. Imprime la imagen de `Assets/Target images/` (o muéstrala en otra pantalla) y ponla delante de la webcam.
2. En el menú, elige un fichero de `Assets/CSV Examples/` (o uno propio en CSV o JSON).
3. Configura el panel **DATA PREPROCESSING** (variable objetivo, imputación, rebalanceo, normalización…) y revisa el *Processing summary*.
4. Elige un visualizador. El análisis aparece en 3D sobre el marcador, con la respuesta escrita en la cabecera.

---

## Repetir el benchmark y el caso Scania

- **Benchmark:** ver [`Benchmark/README.md`](Benchmark/README.md).
- **Caso Scania:** ver [`Caso_Scania/README.md`](Caso_Scania/README.md). En resumen:

```bash
cd Caso_Scania
pip install pandas numpy scikit-learn imbalanced-learn
python scania_coste_analisis.py scania_aps_MVP.csv
```

---

## Datos y licencias

| Datos | Origen | Licencia |
|---|---|---|
| `equipment_anomaly_data.csv` | Kaggle, *Industrial equipment monitoring dataset* (Samudrala) | Apache 2.0 |
| `scania_aps_MVP.csv` | UCI Machine Learning Repository, *APS Failure at Scania Trucks* (Scania CV AB, 2016), subconjunto | CC BY 4.0 |
| Datasets del benchmark y ficheros de ejemplo | Sintéticos, creados por el equipo | CC0 1.0 |

- Las fuentes tipográficas conservan sus propias licencias: Electrolize y Montserrat, SIL Open Font License 1.1; Konect, versión de demostración solo para uso personal.
- Vuforia Engine es software de PTC Inc. y su uso se rige por el [Vuforia Developer Agreement](https://developer.vuforia.com/legal/vuforia-developer-agreement).

## Uso de inteligencia artificial

La matemática del procesador de datos y de los visualizadores se implementó en C# con **Claude Code** (modelo Claude Opus 5.5) y se contrastó con los resultados esperados en Orange y scikit-learn. El proceso completo se describe en el apartado 3.11 del TFM.

## Cómo citar

Equipo DataLens AR. (2026). *Data-Lense: aplicación DataLens AR y material del benchmark* [Repositorio de código fuente]. GitHub. https://github.com/AlejandroBaezaAlvarez/Data-Lense
