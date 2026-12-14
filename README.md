[Uploading README.md…]()
# DataLens AR

DataLens AR es una aplicación de realidad aumentada que prepara un fichero de datos en bruto (CSV o JSON) y muestra el análisis como objetos 3D sobre un marcador impreso. La limpieza, la imputación, el rebalanceo y la normalización se hacen dentro de la propia aplicación, sin programar.

Este repositorio acompaña al Trabajo Final de Máster *DataLens AR* (Máster Universitario en Business Analytics y Data Strategy, EAE Business School, 2026). Contiene el proyecto de Unity, los datos y el material para repetir el benchmark frente a Orange, Python y Power BI y el caso de mantenimiento predictivo con datos de camiones Scania.

> **Estado:** es un MVP. La aplicación se ejecuta en el *Play Mode* del editor de Unity con la webcam del ordenador; no hay una versión instalable (*build*).

---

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
| `BenchMarkDataSet_DataProcessor.csv`, `BenchMarkDataSet_Visualization.csv` | Datasets sintéticos del benchmark (880 y 1.000 filas) | Apartado 3.8 y Anexo II |
| `Benchmark_Orange_Data_Processor.ows`, `Benchmark_Orange_Data-Visualization.ows` | Flujos de Orange del benchmark | Apartados 4.10 y 4.11 |
| `Procesamiento.ipynb`, `Visualizacion.ipynb` | Cuadernos de Python (Google Colab) del flujo manual de un analista | Apartados 4.4, 4.10 y 4.11 |
| `data_processor.ipynb` | Traducción completa de `DataProcessor.cs` a Python | Apartado 4.10 y Anexo III |
| `DataProcessor_documento_procesado_detallado comparacion Python.docx` | Documentación de la traducción a Python y de su ejecución | Anexo III |
| `Pbi benchmark test.pbix` | Informe de Power BI del benchmark | Apartado 4.11 y Anexo III |
| `scania_aps_MVP.csv`, `scania_coste_analisis.py` | Datos y script del caso Scania | Apartados 4.15 a 4.19 y Anexo IV |
| `Estudio_mantenimiento_predictivo_Scania.docx` | Versión extendida del caso Scania | Anexo IV |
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

## Repetir el benchmark

El benchmark compara DataLens AR con tres herramientas sobre los mismos datos (apartados 3.8, 4.10 y 4.11 del TFM).

- **Orange 3.40.0:** abre los dos ficheros `.ows` y, si Orange lo pide, vuelve a seleccionar el CSV correspondiente en el widget *File*.
- **Python:** abre `Procesamiento.ipynb` y `Visualizacion.ipynb` en Google Colab y sube el CSV cuando el cuaderno lo pida. Usan pandas, NumPy, scikit-learn, SciPy, matplotlib y seaborn. `data_processor.ipynb` contiene la traducción completa del `DataProcessor` y se ejecuta igual.
- **Power BI Desktop:** abre `Pbi benchmark test.pbix`. Si cambia la ruta de los datos, actualízala en *Transformar datos → Configuración de origen de datos*.

## Repetir el caso Scania

```bash
pip install pandas numpy scikit-learn imbalanced-learn
python scania_coste_analisis.py scania_aps_MVP.csv
```

El script reproduce los recuentos, las correlaciones, el coste de los seis árboles de decisión, la réplica con SMOTE, el ajuste del umbral y el coste por cada 1.000 camiones (Anexo IV del TFM). Los pasos dentro de DataLens AR se describen en el mismo anexo.

---

## Datos y licencias

| Datos | Origen | Licencia |
|---|---|---|
| `equipment_anomaly_data.csv` | Kaggle, *Industrial equipment monitoring dataset* (Samudrala) | Apache 2.0 |
| `scania_aps_MVP.csv` | UCI Machine Learning Repository, *APS Failure at Scania Trucks* (Scania CV AB, 2016), subconjunto | CC BY 4.0 |
| Datasets del benchmark y ficheros de ejemplo | Sintéticos, creados por el equipo | CC0 1.0 |

- El código y la documentación propios se publican bajo **Apache License 2.0** (`LICENSE`).
- Las atribuciones y el material de terceros (datos, fuentes tipográficas y Vuforia Engine) se detallan en `NOTICE`. La fuente Konect es una versión de demostración solo para uso personal.

## Uso de inteligencia artificial

La matemática del procesador de datos y de los visualizadores se implementó en C# con **Claude Code** (modelo Claude Opus 5.5) y se contrastó con los resultados esperados en Orange y scikit-learn. El proceso completo se describe en el apartado 3.11 del TFM.

## Cómo citar

Equipo DataLens AR. (2026). *Data-Lense: aplicación DataLens AR y material del benchmark* [Repositorio de código fuente]. GitHub. https://github.com/AlejandroBaezaAlvarez/Data-Lense
