# Benchmark: DataLens AR frente a Orange, Python y Power BI

Esta carpeta contiene todo lo necesario para repetir la comparación del TFM (apartados 3.8 y 4.10 a 4.13, y Anexo III). Se usa el mismo fichero en todas las herramientas y se mide el esfuerzo (clics, widgets o líneas de código), la calidad del resultado y los errores silenciosos.

La comparación tiene dos partes:

| Parte | Qué se compara | Fichero de datos |
|---|---|---|
| Preprocesado | Las 13 operaciones del `DataProcessor` de DataLens AR | `Datos/BenchMarkDataSet_DataProcessor.csv` (880 filas × 13 columnas) |
| Visualización | Los visualizadores de DataLens AR | `Datos/BenchMarkDataSet_Visualization.csv` (1.000 filas × 15 columnas) |

Los dos datasets son sintéticos y se diseñaron para que la respuesta correcta se conozca de antemano (duplicados, huecos, outliers, correlaciones y grupos colocados a propósito).

## Contenido

| Carpeta | Fichero | Qué es |
|---|---|---|
| `Datos/` | `BenchMarkDataSet_DataProcessor.csv` | Dataset del preprocesado |
| `Datos/` | `BenchMarkDataSet_Visualization.csv` | Dataset de la visualización |
| `Orange/` | `Benchmark_Orange_Data_Processor.ows` | Flujo de Orange del preprocesado (34 widgets) |
| `Orange/` | `Benchmark_Orange_Data-Visualization.ows` | Flujo de Orange de la visualización |
| `Python/` | `Procesamiento.ipynb` | Preprocesado paso a paso, como lo haría un analista: duplicados, partición 80/20, columnas con demasiados huecos, imputación con mediana y moda, codificación, normalización, pesos de clase y outliers por IQR |
| `Python/` | `Visualizacion.ipynb` | Las vistas de los visualizadores hechas con matplotlib y seaborn (celdas V01 a V12) |
| `Python/` | `data_processor.ipynb` | Traducción completa de `DataProcessor.cs` a Python, para comprobar que da los mismos resultados que la aplicación |
| `Python/` | `Documentacion_traduccion_DataProcessor.docx` | Documentación de la traducción y de su ejecución en Google Colab |
| `PowerBI/` | `Pbi benchmark test.pbix` | Informe de Power BI con la preparación (Power Query y DAX) y las visualizaciones |

## Cómo repetirlo

- **DataLens AR:** carga cualquiera de los dos CSV desde la aplicación (en `Assets/CSV Examples/` hay una copia de cada uno).
- **Orange 3.40.0:** abre los ficheros `.ows`. Si Orange no encuentra el CSV, vuelve a seleccionarlo en el widget *File* desde `Datos/`. La red de correlaciones necesita el complemento *Network*.
- **Python:** abre los cuadernos en Google Colab y sube el CSV de `Datos/` cuando lo pidan. Usan pandas, NumPy, scikit-learn, SciPy, matplotlib y seaborn.
- **Power BI Desktop:** abre el `.pbix`. Si cambia la ruta de los datos, actualízala en *Transformar datos → Configuración de origen de datos*. El diagrama de Sankey usa un visual de AppSource.

Los resultados y la comparación de esfuerzo están en las Tablas 11 a 14 del TFM.
