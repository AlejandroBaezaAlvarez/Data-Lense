# Explicación técnica de Data Lense

*Cómo funciona la aplicación de principio a fin, desde la perspectiva matemática y de visualización de datos.*

---

## 0. Cómo leer esta sección

Data Lense hace una sola cosa, y conviene enunciarla antes de entrar en detalle:

> Coge un fichero de datos tabular (CSV o JSON), lo limpia y lo prepara aplicando el procedimiento estándar de minería de datos, y convierte el resultado en geometría tridimensional que aparece flotando sobre una imagen impresa cuando la enfocas con la cámara.

Todo lo que viene a continuación es el desarrollo de esa frase. El recorrido de un dato, de principio a fin, es este:

```
fichero CSV/JSON
      │
      ▼
[1] Lectura y parsing          → tabla de texto (filas × columnas)
      │
      ▼
[2] DataProcessor              → limpieza, tipado, división train/validación,
      │                          detección de outliers, clasificación del tipo
      │                          de ausencia, imputación, transformaciones
      ▼
   matrices numéricas limpias (NumericData / RawNumericData / CategoricalText)
      │
      ▼
[3] Visualizador seleccionado  → estadística propia (histograma, correlación,
      │                          k-means, árbol, regresión…) y codificación
      │                          visual (posición, altura, color, grosor, tamaño)
      ▼
[4] Geometría 3D               → instancias de dos prefabs (esfera y cubo),
      │                          líneas y mallas, más etiquetas de texto
      ▼
[5] Anclaje AR                 → todo cuelga de un marcador (imagen impresa)
                                 cuya pose estima Vuforia (o ArUco como plan B)
                                 y estabiliza un filtro propio
```

Los apartados siguientes recorren ese esquema al revés de como se construyó, pero en el orden en que resulta más fácil de entender: primero lo mínimo de Unity que hace falta saber, después la parte de realidad aumentada, después el motor de preprocesado (el corazón matemático del proyecto) y por último los visualizadores.

**Origen de la parte matemática.** Nada de lo que hace el preprocesado es invención propia: es la traducción a código de mis apuntes de la asignatura de Minería de Datos. En concreto, la Parte 2 de esos apuntes (por qué faltan datos: MCAR / MAR / MNAR, listwise vs. pairwise, cuándo eliminar una columna, imputación simple vs. predictiva, normalización y la regla de oro contra el *data leakage*), la Parte 4 (desequilibrio de clases) y la Parte 5 (clustering, distancias, detección de anomalías). Los apuntes están incluidos en el propio proyecto, en `Assets/Apuntes Mineria/`, y cada decisión del pipeline se puede rastrear hasta un párrafo concreto de ellos. En cada apartado indico de dónde sale la regla.

---

## 1. Lo mínimo de Unity para entender el resto

Unity es un motor de videojuegos, y eso condiciona cómo está construida la aplicación. Cinco conceptos bastan.

**Escena.** Un fichero (`Assets/Scenes/SampleScene.unity`) que contiene todo lo que existe en la aplicación: cámaras, luces, menús, marcador AR y los objetos que dibujan los datos. La aplicación entera de Data Lense vive en una sola escena; no hay cambio de escena en ningún momento, sólo objetos que se activan y desactivan.

**GameObject.** Un objeto de la escena. Por sí mismo no hace nada: es un contenedor vacío con un nombre y una posición. En la escena hay un GameObject llamado `Visualization`, otro llamado `ImageTarget`, otro llamado `Main Menu`, etc.

**Componente (`MonoBehaviour`).** El comportamiento se añade al GameObject en forma de componentes, que son las clases de C# que hemos escrito. `DataProcessor` es un componente. `OutlierVisualizer` es un componente. Un mismo GameObject puede llevar muchos componentes a la vez, y eso es exactamente lo que ocurre aquí: **los trece visualizadores son trece componentes montados sobre el mismo GameObject**, por eso comparten la misma posición, la misma escala y el mismo sistema de coordenadas, y por eso el menú tiene que destruir lo que dejó uno antes de mostrar el siguiente (de ahí la interfaz `IDataVisualizer`, que obliga a todos a exponer `Clear()`, `ClosePrompt()` y `ResetSelection()`).

**Transform.** Todo GameObject tiene posición, rotación y escala, y puede tener un GameObject *padre*. Las coordenadas de un hijo son **relativas al padre**: si el padre se mueve, el hijo se mueve con él sin enterarse. Este detalle es la clave de toda la realidad aumentada: la visualización es hija del marcador, así que colocar una esfera en `(0.3, 1.2, 0)` significa "30 cm a la derecha y 1,20 m por encima del centro de la imagen impresa", esté esa imagen donde esté. El eje Y es la vertical (hacia arriba), X e Z forman el plano horizontal, y la unidad es el metro.

**Prefab.** Una plantilla de GameObject guardada como fichero, de la que se crean copias en tiempo de ejecución. Data Lense tiene exactamente dos: `Assets/Prefabs/Sphere.prefab` y `Assets/Prefabs/Cube.prefab`. Sobre esto vuelvo en el apartado 2.6, porque tiene más consecuencias de las que parece.

**Ciclo de vida.** Unity llama a ciertos métodos de cada componente en momentos fijos: `Awake()` al crearse, `Start()` antes del primer fotograma, `Update()` una vez por fotograma (60 o más veces por segundo) y `LateUpdate()` una vez por fotograma pero *después* de todos los `Update()`. La distinción importa: la pose del marcador se escribe en `LateUpdate` y las etiquetas de texto se colocan proyectando posiciones del mundo a la pantalla también en `LateUpdate`, así que el estabilizador declara `[DefaultExecutionOrder(-100)]` para ejecutarse primero y que nadie lea una pose a medio actualizar.

Con esto, la arquitectura de la aplicación se resume así:

| GameObject | Componentes que lleva | Papel |
|---|---|---|
| `Manager` | `Main_Menu`, `DataProcessor` | Orquesta la aplicación y procesa los datos |
| `ImageTarget` | `ObserverBehaviour` (Vuforia), `VuforiaTrackingProvider`, `ArUcoTrackingProvider`, `UnifiedTrackable` | El marcador: define el origen de coordenadas |
| `Visualization` | los 13 visualizadores + `VisualizacionOrbit` + `GridFloorDrawer` + `TrackedPoseStabilizer` | Donde se dibujan los datos |
| `ARCamera` | cámara de Vuforia | Ve el mundo real y lo dibuja de fondo |

---

## 2. La parte de Realidad Aumentada

### 2.1 Qué problema resuelve realmente un marcador

Dibujar en 3D sobre el mundo real exige responder a una pregunta puramente geométrica: **¿dónde está la cámara respecto al contenido?** Sin esa respuesta no se puede saber con qué perspectiva dibujar, y el gráfico "flotaría" sin relación con la mesa.

La respuesta se llama **pose**: seis números, tres de posición (dónde) y tres de orientación (hacia dónde), que se suelen escribir juntos como una matriz de transformación de 4×4 o, en Unity, como un `Vector3` más un `Quaternion`. Un marcador es simplemente un objeto del que conocemos de antemano su geometría exacta —una imagen plana de tamaño conocido— y que por tanto permite resolver la pose a partir de una sola fotografía.

La cadena matemática es siempre la misma:

1. **Detectar** en la imagen de la cámara unos puntos que sabemos a qué punto del marcador corresponden.
2. Con esas correspondencias 2D↔3D, **estimar la homografía** (la matriz 3×3 que relaciona el plano del marcador con el plano de la imagen).
3. **Descomponer** esa homografía en rotación y traslación, conocidos los parámetros internos de la cámara (distancias focales `fx`, `fy` y centro óptico `cx`, `cy`).

El resultado es la pose del marcador respecto a la cámara. Unity la aplica al `Transform` del `ImageTarget`, y como la visualización es hija suya, aparece pegada al papel.

### 2.2 Vuforia, paso a paso y de principio a fin

Vuforia es el SDK comercial que hace los pasos 1–3 por nosotros. El procedimiento completo, tal y como se hizo en este proyecto:

**Paso 1 — Crear la cuenta.** En `developer.vuforia.com`, registro gratuito. La cuenta es lo que da acceso a las dos cosas que necesitamos: la clave de licencia y el gestor de objetivos.

**Paso 2 — Obtener la clave de licencia.** En *Develop → License Manager → Get Development Key* se crea una licencia (plan Basic, gratuito) y se le pone un nombre. Vuforia devuelve una cadena larga en base64. Esa clave es la que autoriza al motor a arrancar; sin ella la aplicación compila pero Vuforia se niega a inicializarse.

**Paso 3 — Crear la base de datos de objetivos.** En *Develop → Target Manager → Add Database*, tipo **Device** (la base de datos viaja dentro de la app; las de tipo Cloud consultan un servidor, que aquí no hace falta). La nuestra se llama `DataLense`.

**Paso 4 — Subir la imagen objetivo.** Dentro de la base de datos, *Add Target → Single Image*. Se sube el fichero y **se indica su anchura en unidades de escena**. Este número es importante y se malinterpreta a menudo: no es una preferencia estética, es el factor de escala del mundo. Si declaras que el marcador mide 1 unidad de ancho y en la realidad mide 20 cm, entonces 1 unidad de Unity equivale a 20 cm reales, y un gráfico de "1,2 de alto" medirá 24 cm sobre la mesa. En nuestra base de datos el objetivo se llama `davinci_a_minimalist_logo_for_a_data_visualization_startup` y está declarado con tamaño `1.000000 1.000000`, como se puede comprobar abriendo `Assets/StreamingAssets/Vuforia/DataLense.xml`.

Vuforia puntúa la imagen de 0 a 5 estrellas. La puntuación no es arbitraria: mide **cuántos puntos característicos detectables y bien distribuidos** tiene la imagen. Un punto característico es, en la práctica, una esquina —una zona donde el gradiente de intensidad cambia bruscamente en dos direcciones—. De ahí las reglas prácticas: mucho contraste local, formas irregulares, nada de degradados suaves, nada de patrones repetidos (que crean correspondencias ambiguas) y nada de simetrías (que hacen que la pose tenga varias soluciones válidas).

**Paso 5 — Descargar la base de datos.** Botón *Download Database → Unity Editor*. Se obtiene un `.unitypackage` que, al importarlo, deja dos ficheros en `Assets/StreamingAssets/Vuforia/`:

- `DataLense.xml` — el índice legible: nombre del objetivo y su tamaño físico.
- `DataLense.dat` — los datos binarios: los descriptores de los puntos característicos extraídos de la imagen. Es contra este fichero contra el que se comparan, fotograma a fotograma, los puntos vistos por la cámara.

**Paso 6 — Instalar el motor Vuforia en el proyecto.** Se descarga aparte el paquete *Vuforia Engine* (aquí, versión 11.4.4) y se importa. Añade las librerías nativas, los *shaders* del fondo de vídeo y los menús `GameObject → Vuforia Engine` del editor.

**Paso 7 — Meter la cámara de Vuforia.** Se elimina la `Main Camera` por defecto de la escena y se añade `GameObject → Vuforia Engine → AR Camera`. Esta cámara hace dos cosas a la vez: dibuja la imagen de la webcam como fondo (*video background*) y renderiza el contenido 3D encima con la perspectiva correcta.

**Paso 8 — Pegar la clave de licencia y activar la base de datos.** Con la AR Camera seleccionada, *Open Vuforia Engine configuration*, y ahí se pega la clave del paso 2. Esa configuración se guarda en `Assets/Resources/VuforiaConfiguration.asset` — se puede abrir con un editor de texto y ver los campos `vuforiaLicenseKey`, `maxSimultaneousImageTargets: 1`, `cameraFocusModeSetting: 2` (enfoque continuo) y `version: 11.4.4`. En el mismo panel se marcan la base de datos `DataLense` y el objetivo que contiene para que se carguen al arrancar.

**Paso 9 — Crear el Image Target.** `GameObject → Vuforia Engine → Image Target`, y en su Inspector se elige la base de datos `DataLense` y el objetivo. Unity crea un GameObject plano con la imagen previsualizada; ese objeto lleva el componente `ObserverBehaviour`, que es quien recibe de Vuforia los cambios de estado del seguimiento.

**Paso 10 — Colgar el contenido del marcador.** Todo lo que deba aparecer sobre la imagen se hace **hijo** del `ImageTarget`. A partir de ahí Vuforia lo activa cuando detecta la imagen y lo desactiva cuando la pierde, sin que nosotros escribamos una línea.

**Paso 11 — Permisos y ejecución.** En el Editor, Vuforia usa la webcam del PC directamente. En una build hay que pedir permiso de cámara en tiempo de ejecución; `Main_Menu.ActivateARWithAuth()` llama a `Application.RequestUserAuthorization(UserAuthorization.WebCam)` y sólo activa la parte AR si el usuario acepta.

### 2.3 Los estados del seguimiento y por qué importan

Vuforia no informa de "veo / no veo", sino de un estado por fotograma. Los tres relevantes:

- `TRACKED` — la cámara está viendo la imagen y la pose se calcula directamente de ella. Es la situación buena.
- `EXTENDED_TRACKED` — la imagen ya **no** se ve, pero el motor sigue estimando la pose usando el seguimiento del dispositivo (odometría visual del entorno). La pose sigue llegando, pero es notablemente más ruidosa.
- `NO_POSE` — no hay pose.

`VuforiaTrackingProvider` trata `EXTENDED_TRACKED` como "visible" (si no, el gráfico parpadearía cada vez que el marcador sale medio segundo de cuadro), pero lo marca aparte con la propiedad `IsDegraded`, y el estabilizador la consulta para filtrar más agresivamente durante ese modo degradado.

### 2.4 La capa propia: un tracking intercambiable

Vuforia tiene un límite práctico: en una build de Windows Standalone no hay `VuforiaEngine.dll` y el motor no arranca. Para que la aplicación no dependiera de eso, el seguimiento está detrás de una interfaz:

```
ITrackingTarget          ← contrato: IsTracked, Position, Rotation, Pose, OnTrackingChanged
   ├── VuforiaTrackingProvider   (envuelve el ObserverBehaviour de Vuforia)
   └── ArUcoTrackingProvider     (implementación propia sobre la webcam)

UnifiedTrackable         ← elige uno de los dos y es el único al que hablan los visualizadores
```

Los trece visualizadores sólo conocen `UnifiedTrackable`: preguntan `IsTracked` y se suscriben a `OnTrackingChanged` para mostrarse u ocultarse. No saben qué tecnología hay debajo.

El camino ArUco es implementación propia y sigue la cadena clásica de detección de marcadores cuadrados, en `ArUcoDetector` y `ArUcoPoseEstimator`:

1. **Escala de grises.** Media ponderada de los canales de color.
2. **Umbralizado adaptativo** por el método de Bradley–Roth, usando una **imagen integral**: para cada píxel se compara su valor con la media de su vecindario, y esa media se obtiene en tiempo constante mediante sumas de área de la imagen integral. Es lo que permite detectar el marcador con iluminación desigual.
3. **Búsqueda de contornos cerrados** y filtrado de los que se aproximan a un cuadrilátero.
4. **Muestreo de la rejilla de bits** dentro de cada cuadrilátero (6×6 para el diccionario `DICT_6X6_250`) y decodificación.
5. **Distancia de Hamming** contra los identificadores del diccionario, en las cuatro rotaciones posibles. La redundancia del diccionario es lo que permite corregir errores de lectura.
6. **Estimación de pose**: se normalizan las cuatro esquinas restando el centro óptico y dividiendo por las focales, se calcula la homografía `H` que lleva las esquinas del marcador (coordenadas conocidas, `±s/2`) a esas esquinas normalizadas, y se descompone. Las dos primeras columnas de `H` son, salvo un factor de escala λ, las dos primeras columnas de la matriz de rotación:

   λ = 2 / (‖h₁‖ + ‖h₂‖),  r₁ = λh₁,  r₂ = λh₂,  t = λh₃,  r₃ = r₁ × r₂

   y se reortonormaliza la base (porque el ruido hace que `r₁` y `r₂` no salgan exactamente perpendiculares). El signo de λ se elige para que el marcador quede delante de la cámara.

Aquí aparece un detalle interesante desde el punto de vista de la medida: las focales `fx`, `fy` son *las de la webcam física*, no las de la cámara virtual de Unity. Derivarlas del `fieldOfView` del objeto `Camera` de Unity (60° por defecto) producía un error de escala de aproximadamente el 40 % frente a una webcam típica, porque el campo de visión vertical real de una webcam ronda los 43°. El componente expone `webcamVerticalFovDegrees = 43.3` y calcula los intrínsecos a partir de él.

### 2.5 El estabilizador: un problema de amplificación geométrica

Este es probablemente el punto más interesante de la parte AR, y es un problema de **escala**, no de programación.

La pose estimada de cualquier marcador tiene ruido residual, incluso con el marcador quieto sobre una mesa. Ese ruido es invisible si el contenido mide lo mismo que el marcador. Pero aquí el contenido mide del orden de **377 anchuras de marcador de alto** y gira alrededor de un pivote situado en el propio marcador. La consecuencia es una amplificación puramente geométrica:

- Un grado de **inclinación** del marcador barre la punta del gráfico a lo largo de aproximadamente el **1,8 % de su propia altura**.
- Un grado de **giro** alrededor del eje vertical sólo lo hace rotar sobre sí mismo: no desplaza la punta.
- Un milímetro de **traslación** sigue siendo un milímetro.

Es decir: de los seis grados de libertad de la pose, uno solo (la inclinación) concentra casi todo el temblor visible. Filtrar por igual los seis no funciona: mantener el error de inclinación por debajo de dos décimas de grado exige un filtro con frecuencia de corte cercana a **0,5 Hz**, que retrasa cualquier movimiento real un tercio de segundo.

La solución implementada en `TrackedPoseStabilizer` tiene dos piezas.

**(a) Corrección de verticalidad (`upright`).** Se amortigua únicamente la inclinación, dejando intactos el giro y la traslación. Matemáticamente: se toma el vector "arriba" del marcador, se suaviza con un filtro muy lento (frecuencia de corte 0,08 Hz, constante de tiempo ≈ 2 s) y se aplica al contenido la **rotación mínima** que lleva el eje "arriba" del marcador al eje suavizado. Por construcción, una rotación mínima entre dos vectores no introduce giro alrededor de ellos, de modo que la componente de giro conserva toda su capacidad de respuesta. Esto no cuesta nada en fidelidad porque un marcador apoyado en una mesa no se inclina: casi toda esa lectura era ruido.

**(b) Filtro de un euro** (*one-euro filter*, Casiez, Roussel y Vogel, 2012). Es un filtro paso bajo exponencial cuya frecuencia de corte **depende de la velocidad**:

- Suavizado exponencial: `x̂ₜ = x̂ₜ₋₁ + α·(xₜ − x̂ₜ₋₁)`, con `α = 1 / (1 + τ/Δt)` y `τ = 1/(2π·f_c)`.
- En reposo, `f_c` es muy baja (0,15 Hz con el mando de *stillness* al máximo) y el ruido desaparece.
- Cuando el marcador se mueve de verdad, `f_c` sube hasta un techo, y el filtro deja de estorbar.

Los cuatro detalles que hacen que funcione, y que son decisiones de medida más que de código:

1. **Una sola frecuencia de corte para toda la pose.** Filtrar rotación y posición por separado deforma un sólido rígido: el gráfico se inclina fuera del pivote sobre el que se apoya.
2. **La velocidad se mide en la punta del contenido**, en unidades de "alturas de contenido por segundo". Un radián de rotación del marcador desplaza la punta tanto como una altura entera de traslación; expresar ambas en la misma unidad es lo que permite que un único número represente a las dos, y además sobrevive al zoom del usuario.
3. **La velocidad se suaviza como vector con signo** antes de tomar su módulo. Si se suaviza el módulo, el ruido —que siempre es positivo tras tomar una distancia— se hace pasar por velocidad real y abre el filtro justo cuando debería cerrarlo.
4. **El techo de la frecuencia de corte lo impone la tasa de muestreo del tracker.** La cámara entrega unos 30 poses/s y el renderizado va a 60+ fps; abrir el filtro a 12 Hz no sigue mejor al marcador, sólo reproduce la escalera entre muestras. El componente mide el intervalo real entre poses y garantiza suavizar sobre al menos 1,5 muestras.

Además, el **suelo de ruido se mide en tiempo real** en lugar de fijarse a mano (rápido para bajar, lento para subir, de modo que converge al nivel de reposo e ignora los gestos), porque un valor ajustado a la iluminación de una habitación es incorrecto en la siguiente.

### 2.6 Por qué todo está hecho con una esfera y un cubo

En `Assets/Prefabs/` hay exactamente dos prefabs, y ninguno tiene lógica: son un `MeshFilter` apuntando a la malla primitiva de Unity (esfera y cubo) más un `MeshRenderer`. Nada más.

Con esos dos objetos y tres primitivas de Unity más (`LineRenderer` para las líneas, `Mesh` generada por código para la superficie 3D, y `TextMeshPro` sobre un lienzo para el texto) se construyen **las trece visualizaciones**. Lo único que cambia entre un gráfico y otro es qué se le hace a cada copia: dónde se coloca, cuánto se escala en cada eje y de qué color se pinta.

Esto no es una limitación, es la idea central de la visualización de datos aplicada a un motor 3D. Un gráfico es una **codificación**: una correspondencia entre una magnitud del dato y un canal visual. Los canales disponibles aquí son posición (X, Y, Z), tamaño (escala en tres ejes), color (tono y luminancia) y opacidad; la forma concreta del objeto es irrelevante mientras sea neutra. Por eso el reparto de papeles es consistente en toda la aplicación:

| Primitiva | Qué representa | Dónde se usa |
|---|---|---|
| **Cubo** | una magnitud agregada, apilable, con base en el suelo | barras del histograma, celdas de la distribución conjunta, torres de correlación, torres de calidad, hojas del árbol |
| **Esfera** | un individuo o un nodo sin dirección privilegiada | filas en outliers y k-means, nodos de la red de correlaciones y del Sankey, KPIs, nodos internos del árbol |
| **Línea** (`LineRenderer`) | una relación o una secuencia | serie temporal, predicción y su banda, aristas de la red, tubos del Sankey, rejilla del suelo, wireframe |
| **Malla generada** | una función continua de dos variables | superficie 3D |

Hay además una razón de rendimiento. El visualizador de outliers puede dibujar miles de esferas; crear miles de GameObjects (cada uno con su Transform, su Renderer y su coste de recorrido de escena) hunde la tasa de refresco. En su lugar se usa **GPU instancing**: una sola malla, un solo material, y un array de matrices de transformación que se envían a la GPU en lotes de 1023 (`Graphics.DrawMeshInstanced`). Las esferas dejan de ser objetos de la escena y pasan a ser filas de una matriz, que es exactamente lo que son conceptualmente. Por eso el visualizador también limita a 4000 los puntos dibujados: **siempre dibuja todos los outliers** y submuestrea uniformemente el resto, porque lo que importa de la nube normal es su forma, no cada fila.

---

## 3. `DataProcessor`: el motor de preprocesado

Es el script más importante del proyecto (unas 2.500 líneas) y el que concentra la parte matemática. Su función es que **el usuario no tenga que preprocesar nada**: carga el fichero y la aplicación aplica por detrás todo el procedimiento que en Orange habría que montar widget a widget.

Esa es la tesis del proyecto, y conviene dejarla explícita: en Orange, el flujo `File → Feature Statistics → Preprocess → Data Sampler → …` exige que el usuario sepa *qué* imputar, *cuándo* normalizar y *en qué orden* hacerlo, y un error de orden (imputar antes de dividir) invalida silenciosamente el resultado. Data Lense toma esas decisiones por él, con reglas justificadas y visibles en el informe de calidad, y deja abiertos sólo los mandos que realmente cambian la interpretación.

### 3.1 El pipeline completo, y por qué ese orden

`ProcessData()` ejecuta, en este orden exacto:

| # | Etapa | Qué hace |
|---|---|---|
| 1 | `CsvToTable` / `JsonToTable` | Parsear el fichero a tabla de texto |
| 2 | `NormalizeHeader` | Nombres de columna únicos y no vacíos |
| 3 | `RemoveExactDuplicates` | Eliminar filas idénticas |
| 4 | `RemoveOldVersions` | Dejar una fila por `id`, la de fecha más reciente |
| 5 | `CountMissingCells` | Contar nulos (después de deduplicar) |
| 6 | `DetectColumnTypes` | Numérica / categórica / fecha / texto / ID |
| 7 | **`TrainValidationSplit`** | **División 80/20 — la regla de oro** |
| 8 | `ComputeTrainMissingPercent` | Porcentaje de nulos *sólo en entrenamiento* |
| 9 | `DetectOutliers` | IQR + Z-score sobre entrenamiento |
| 10 | `ClassifyMissingData` | MCAR / MAR / MNAR |
| 11 | `DropBadColumns` | Constantes y duplicadas (\|r\| > 0,99) |
| 12 | `StructuralCleanup` | Columnas con demasiados nulos + listwise deletion |
| 13 | `ImputeMissingValues` | Imputación + indicadores MNAR |
| 14 | `ApplyClassImbalance` | Rebalanceo de clases (sólo entrenamiento) |
| 15 | `EncodeCategorical` | Label o One-Hot |
| 16 | `CaptureRawNumericData` | Copia en unidades originales |
| 17 | `NormalizeData` | Z-score (si está activado) |
| 18 | `DetectOutliers` (2.ª vez) | Reindexar outliers contra las filas finales |
| 19 | `BuildDataArrays` | Matrices que consumen los visualizadores |
| 20 | `GenerateReport` | Informe de calidad legible |

**El orden no es casual, es la parte metodológicamente importante.** Los apuntes lo enuncian como regla de oro (Parte 2): *"separa primero entrenamiento/validación, e imputa solo con los datos de entrenamiento"*, porque si calculas una media sobre todo el fichero para rellenar huecos, el modelo acaba viendo información de las filas con las que se supone que lo vas a examinar — eso es **data leakage**, y hace que el resultado parezca mejor de lo que es.

En esta implementación esa regla se lleva más lejos de lo habitual: no sólo la imputación, sino **toda decisión que "tenga una opinión" sobre los datos** se toma mirando exclusivamente las filas de entrenamiento. Eso incluye los límites de outliers, el porcentaje de nulos que decide si se tira una columna, la clasificación MCAR/MAR/MNAR, el mapeo de códigos de las categóricas y la media y desviación del Z-score. De ahí que existan dos diccionarios distintos, `MissingPercent` (todas las filas, sólo para informar) y `TrainMissingPercent` (entrenamiento, para decidir).

### 3.2 Lectura del fichero

El lector de CSV detecta el separador contando comas y puntos y comas en la primera línea, y respeta las comillas dobles (incluidas las comillas escapadas `""`). El de JSON acepta un array de objetos y deduce las columnas de las claves.

Un detalle con consecuencias estadísticas: `TryParseNumber` acepta tanto notación anglosajona (`1234.56`, `1,234.56`) como europea (`1234,56`, `1.234,56`). Cuando hay punto y coma a la vez, el separador decimal es el que está más a la derecha. Esto importa porque, si `"0,58"` no se reconoce como número, la columna entera se degrada a categórica y desaparece de todos los análisis numéricos — un fallo silencioso que cambia por completo el resultado de un fichero exportado en configuración regional española.

### 3.3 Duplicados y versiones

Dos limpiezas distintas:

- **Duplicados exactos**: filas cuya concatenación de todas las celdas coincide.
- **Versiones antiguas**: si el fichero tiene una columna de identificador (`id`) y una de fecha (`fecha`), se agrupan las filas por identificador y se conserva únicamente la de fecha más alta. Las filas sin identificador se conservan todas. La comparación de fechas intenta primero `DateTime`, luego número, y si no, orden alfabético.

### 3.4 Detección de tipos y de columnas identificador

Cada columna se recorre contando cuántos valores presentes son número, cuántos son fecha y cuántos distintos hay:

- todos numéricos → **Numeric**;
- todas fechas → **DateTime**;
- si no, se calcula la **razón de unicidad** = valores distintos / valores presentes: por encima de 0,9 con más de 10 filas → **Text** (texto libre), si no → **Categorical**.

Detectar identificadores merece un párrafo propio porque es donde la heurística ingenua falla de forma instructiva. La primera versión marcaba como ID toda columna numérica con "casi todos los valores distintos" — que es la definición de una **variable continua**. En el fichero de ejemplo `equipment_anomaly_data.csv`, las cuatro columnas de sensores tienen 7.672 valores distintos en 7.672 filas, así que las cuatro se marcaban como identificadores y el visualizador de calidad las ocultaba: desaparecían exactamente las columnas que había que mirar. La regla correcta es que un identificador numérico es un **contador de filas**: enteros, nunca repetidos y cubriendo un rango consecutivo (`|(max − min + 1) − n| < 0,5`).

Lo mismo por el nombre: buscar `"id"` como subcadena marcaba `humidity`, `salida`, `ciudad`, `rapidez` y `Madrid`. Ahora el nombre se parte en palabras (por separadores y por transiciones camelCase) y se compara palabra a palabra.

### 3.5 División entrenamiento / validación

`TrainValidationSplit()` baraja los índices con un `Random(randomSeed)` —semilla fija, 42 por defecto, para que el mismo fichero dé siempre el mismo resultado— mediante un barajado de Fisher–Yates, y asigna el 80 % a entrenamiento y el 20 % a validación. El 80/20 es el reparto que los propios apuntes señalan como típico (widget *Data Sampler* de Orange).

Si una etapa posterior borra filas (listwise deletion), los índices se **reasignan**, no se recalculan: cada fila conservada mantiene su pertenencia a entrenamiento o validación en su nueva posición.

### 3.6 Detección de outliers: dos criterios a la vez

Se marca como outlier todo valor que cumpla **cualquiera** de estos dos tests:

- **Regla del rango intercuartílico (IQR)**: fuera de `[Q1 − k·IQR, Q3 + k·IQR]`, con `k = 1,5` (valor clásico de Tukey). `IQR = Q3 − Q1`.
- **Z-score**: `|z| > 3`, con `z = (x − μ)/σ`.

Los dos se complementan precisamente porque fallan en sentidos opuestos. El Z-score usa la media y la desviación típica, que son **no robustas**: un solo valor extremo desplaza μ y dispara σ, de modo que el propio outlier se esconde a sí mismo. La regla IQR usa cuartiles, que son robustos, pero asume una distribución razonablemente simétrica y en una muy asimétrica marca como anómala una cola que es perfectamente normal. Aplicar ambos y unir los resultados es más conservador (marca de más antes que de menos), que es lo correcto cuando el objetivo es *avisar al usuario*, no eliminar automáticamente.

Los percentiles se calculan con **interpolación lineal**: para el percentil *p*, `rank = p·(n−1)`, y si `rank` cae entre dos posiciones se interpola linealmente entre ambos valores. Es el mismo convenio que usan NumPy y Orange por defecto.

Dos precauciones: los límites se calculan **sólo sobre las filas de entrenamiento** (no puede contaminar la validación), y la segunda pasada, la que se usa para dibujar, excluye además las **filas sintéticas** creadas por SMOTE u *oversampling*. Si no, la aplicación mostraría al usuario "outliers" que no existen en su fichero, sino que los inventó el propio rebalanceo.

### 3.7 MCAR, MAR y MNAR: qué son y cómo se implementan

Este es el apartado que más directamente sale de los apuntes (Parte 2), y también el más delicado, porque **la ausencia de un dato es en sí misma un dato**.

**Las definiciones.**

| Tipo | Significado | Ejemplo de los apuntes | Peligro |
|---|---|---|---|
| **MCAR** (*Missing Completely At Random*) | La probabilidad de que falte **no depende de nada**: ni del valor ausente ni de ninguna otra variable | Un sensor que falla al azar | Bajo: sólo pierdes información |
| **MAR** (*Missing At Random*) | La probabilidad de que falte depende de **otra variable que sí observas** | Los jóvenes no declaran su sueldo: depende de la edad, que sí tienes | Sesga si lo ignoras, pero se corrige bien si lo modelas |
| **MNAR** (*Missing Not At Random*) | La probabilidad de que falte depende **del propio valor que falta** | Quien gana muchísimo no dice cuánto gana | El peor: aunque imputes, el sesgo permanece |

En notación formal, siendo `R` el indicador de ausencia (1 = falta), `X_obs` lo observado y `X_mis` lo ausente:

- MCAR: `P(R | X_obs, X_mis) = P(R)`
- MAR: `P(R | X_obs, X_mis) = P(R | X_obs)`
- MNAR: `P(R)` depende de `X_mis`

**Cómo se detecta cada uno en el código** (`ClassifyMissingData`):

**Test de MAR.** Si la ausencia de la columna *c* depende de otra variable observable *o*, entonces el valor medio de *o* debería ser distinto en las filas donde *c* falta y en las que no. Para cada otra columna numérica se construye el vector binario de ausencia y se calcula el tamaño del efecto estandarizado, que es esencialmente una **d de Cohen**:

```
d = | media(o | c falta) − media(o | c presente) | / σ_agrupada(o)
```

Si `d > 0,3` para alguna otra columna, la ausencia se clasifica como **MAR**. El umbral está justificado: Cohen (1988) sitúa `d = 0,2` como efecto pequeño y `d = 0,5` como medio; 0,3 capta efectos pequeño-medianos, que ya son motivo suficiente para sospechar que la ausencia no es aleatoria. (La primera versión usaba 0,5 y sólo detectaba diferencias muy marcadas.) Se exigen al menos 2 filas en cada grupo para que las medias tengan sentido.

**Test de MNAR.** Aquí hay que ser honesto: MNAR es, en principio, **indetectable mirando sólo los datos**, porque depende del valor que precisamente no tienes. Lo que se implementa es una heurística de sospecha, y el informe lo llama "sospecha de MNAR", no certeza. Se exigen tres condiciones simultáneas:

1. **Asimetría fuerte**: `|skewness| > 1,5`.
2. **Muchos nulos**: más del 20 % (medido sobre entrenamiento).
3. **Que no se haya detectado MAR**: si la ausencia se explica por otra variable observable, es MAR, no MNAR.

La asimetría se calcula con el estimador muestral corregido (`g1` ajustado, el mismo de Excel y de la mayoría de paquetes estadísticos):

```
skew = [ n / ((n−1)(n−2)) ] · Σ ((xᵢ − μ)/σ)³
```

El razonamiento de la heurística: si el mecanismo es "los valores altos no se declaran", lo que queda observado es la parte baja de la distribución y aparece asimetría marcada, y además faltan muchos. La versión anterior usaba `|skew| > 1` y `> 10 %` de nulos y generaba muchísimos falsos positivos, porque una columna puede ser asimétrica sin ser MNAR (los ingresos lo son casi siempre).

**Jerarquía de decisión**: MAR → MNAR → MCAR. MCAR es la clase por defecto, la que queda cuando ningún test dispara.

**Qué se hace con cada tipo.** Aquí es donde la clasificación deja de ser decorativa:

- **MCAR con pocos nulos (< 5 %)** → **listwise deletion**: se borran las filas con nulo. Los apuntes lo justifican explícitamente: si la ausencia es puramente aleatoria y afecta a poco, borrar no sesga la media y evita inventar datos. Es la única situación en la que borrar filas es estadísticamente inofensivo.
- **MCAR con más nulos, o MAR** → imputación (apartado 3.9).
- **MNAR** → imputación **más columna indicadora**. Antes de rellenar, se guarda la máscara de ausencia y se añade una columna nueva llamada `<columna>_faltaba` con 1/0. Esto es fundamental: si el hecho de faltar tiene significado propio ("este cliente no quiso decir su sueldo"), rellenar el hueco borra esa señal para siempre. La columna indicadora la conserva. Estas columnas se registran en `IndicatorColumns` y quedan **excluidas de la normalización Z-score**, porque estandarizar una bandera 0/1 la convierte en algo como −0,4 / 2,3 y destruye su significado.

### 3.8 Eliminación de columnas

Tres criterios, todos de los apuntes ("¿cuándo elimino una columna entera?"):

1. **Constantes**: un solo valor distinto en entrenamiento. No aportan información (varianza cero).
2. **Duplicadas**: correlación de Pearson `|r| > 0,99` con otra columna numérica. Información duplicada; se conserva la primera.
3. **Demasiados nulos**: fracción de nulos en entrenamiento **estrictamente mayor** que `highMissingDropRatio = 0,40`. Es el umbral del 40 % que aparece literalmente en los apuntes.

Nunca se eliminan las columnas de identificador ni de fecha, porque tienen papel estructural (deduplicación por versión y ordenación cronológica).

### 3.9 Imputación: la heurística automática

Para cada columna numérica se decide entre **media** y **mediana** con esta regla:

```
asimétrica  =  |media − mediana| > 0,3·σ   OR   |skew| > 0,8   OR   la columna tiene outliers
base        =  asimétrica ? mediana : media
```

El fundamento estadístico es el de siempre: la media es el estimador eficiente de la tendencia central en una distribución aproximadamente simétrica, pero tiene **punto de ruptura 0** (un solo valor extremo puede arrastrarla arbitrariamente lejos), mientras que la mediana tiene punto de ruptura 0,5 (hace falta corromper la mitad de los datos para moverla). Las tres condiciones son tres formas distintas de detectar lo mismo desde ángulos distintos: separación entre media y mediana, asimetría del tercer momento, y presencia de valores extremos ya detectados.

Para las columnas **categóricas** se imputa siempre con la **moda** (el valor más frecuente en entrenamiento). No hay alternativa razonable: la media de "Turbina", "Bomba" y "Compresor" no existe.

Todos los parámetros de imputación calculados se guardan en `NumericImputeParams` y `CategoricalImputeParams`, otra vez **calculados sólo con las filas de entrenamiento**, que es precisamente el sentido de guardarlos.

### 3.10 El refinamiento con Random Forest, y qué son sus tres mandos

Rellenar con la media deja todas las celdas ausentes de una columna con el mismo número, lo que —como dicen los apuntes— "aplana la variabilidad real de los datos": reduce artificialmente la varianza y debilita las correlaciones con las demás variables. La alternativa que los apuntes llaman **imputación predictiva** consiste en *predecir* el valor que falta a partir de las demás columnas de esa misma fila.

Data Lense implementa ese refinamiento con un **Random Forest de regresión propio**, escrito desde cero en el mismo fichero (no hay dependencias externas), con un esquema iterativo al estilo de MICE / missForest:

```
1. Rellenar provisionalmente todos los huecos con la base (media o mediana).
2. Repetir rfMaxIterations veces (5 por defecto):
     para cada columna j que tenga huecos:
        entrenar un Random Forest con:
            X = las demás columnas numéricas (ya rellenas)
            y = los valores observados de j
            sólo sobre filas de ENTRENAMIENTO en las que j está observado
        predecir con él los huecos de j y sustituirlos
```

Es iterativo porque en la primera pasada las demás columnas todavía están rellenas con la media; a medida que van mejorando, mejora también la predicción de las siguientes. Los valores convergen rápido, de ahí que 5 iteraciones basten.

**Qué es un Random Forest, en dos párrafos.** Un **árbol de regresión** parte los datos en dos repetidamente: en cada nodo elige una variable y un umbral (`x_f ≤ t`) y divide las filas en dos grupos, buscando que dentro de cada grupo los valores de `y` sean lo más parecidos posible. El criterio que usa esta implementación es la **suma de errores cuadráticos (SSE)** de los dos hijos, calculada eficientemente con sumas acumuladas:

```
SSE = Σ y²  −  (Σ y)² / n        (para cada lado)
puntuación = SSE_izquierda + SSE_derecha       → se elige el corte que la minimiza
```

Cuando el nodo ya no se puede o no se debe partir, se convierte en **hoja** y predice la media de las filas que contiene.

Un árbol solo tiene mucha varianza: cambia bastante si cambian un poco los datos. Un **bosque** entrena muchos árboles distintos y promedia sus predicciones, lo que reduce la varianza sin aumentar el sesgo. La diversidad entre árboles se consigue de dos formas, ambas presentes en el código:

- **Bagging**: cada árbol se entrena sobre una muestra con reemplazo del mismo tamaño que el conjunto original (`samples[i] = rng.Next(n)`).
- **Submuestreo de variables**: en cada nodo sólo se consideran `√p` variables elegidas al azar de las `p` disponibles (`numFeatures = max(1, (int)√featureCount)`), que es el valor por defecto clásico.

Y de ahí salen exactamente los tres deslizadores que ve el usuario:

| Mando | Qué controla | Efecto matemático | Rango en la app |
|---|---|---|---|
| **RF Trees** (`rfNumTrees`, 30) | Cuántos árboles se promedian | Más árboles = menos varianza de la predicción, con rendimientos decrecientes (≈ 1/√T); nunca produce sobreajuste, sólo cuesta tiempo | 5 – 100 |
| **RF Depth** (`rfMaxDepth`, 6) | Profundidad máxima de cada árbol | Es el **control de sesgo-varianza**: poco profundo = modelo rígido que no capta interacciones (sesgo alto); muy profundo = cada hoja con muy pocas filas, memorizando ruido (varianza alta) | 2 – 15 |
| **RF Min Leaf** (`rfMinLeaf`, 5) | Mínimo de muestras para seguir partiendo | Regularización: impide hojas construidas sobre 1 o 2 filas, cuya media no es estimación de nada | 1 – 20 |

Un árbol también se detiene si la varianza del nodo es prácticamente cero (< 1e-9), es decir, si ya no queda nada que explicar.

La semilla de cada bosque se deriva de `randomSeed` combinada con el índice de columna y el número de iteración, de modo que el resultado es **totalmente reproducible**: el mismo CSV con los mismos ajustes da exactamente los mismos números.

### 3.11 Las dos transformaciones, y por qué son dos

En el panel del usuario, la sección **TRANSFORMATIONS** tiene dos interruptores. Son dos porque resuelven **dos problemas distintos y no relacionados**: uno es de *escala* y otro es de *tipo*.

**(a) Normalización Z-score — problema de escala.** `z = (x − μ)/σ`, columna a columna.

Su razón de ser, textualmente en los apuntes: que una variable con números grandes (salario, 18.000–100.000 €) no aplaste a otra con números pequeños (edad, 0–100) simplemente por tener cifras mayores. Cualquier método basado en **distancias** (k-means, k-NN, SVM) o en la magnitud de los coeficientes suma las diferencias de todas las variables, y sin estandarizar la variable de números grandes domina la suma sin que eso signifique que es más relevante. No cambia la forma de la distribución, sólo la regla con la que se mide.

Detalles de implementación que importan:

- Se usa la **desviación típica muestral** (denominador `n−1`, corrección de Bessel), que es el estimador insesgado de la varianza y lo que calculan Orange y scikit-learn. La diferencia con `n` es mínima con muchas filas, pero es lo estadísticamente correcto y ser coherente en todo el pipeline evita discrepancias entre el informe y los gráficos.
- μ y σ se calculan **sólo con entrenamiento**.
- Se excluyen las columnas indicadoras 0/1, el identificador, la fecha y **la variable objetivo** (estandarizar la etiqueta no tiene sentido).
- **Está desactivada por defecto**, y esta es una decisión de visualización, no de estadística: esta aplicación es un visor de datos, y una vez estandarizados, todos los números en pantalla son adimensionales — una suma o una media de Z-scores es siempre ≈ 0 y no le dice nada al usuario. Los visualizadores que realmente necesitan escalas comparables (k-means y la superficie 3D) **estandarizan su propia entrada internamente**, así que dejarla apagada no cuesta nada.
- Por eso existe `RawNumericData`: una copia de los valores en **unidades originales**, capturada justo antes de normalizar. Los visualizadores usan `NumericData` para la *geometría* y `GetDisplayValues()` (que devuelve `RawNumericData`) para todo número que el usuario vaya a **leer**: totales de KPI, pesos de flujo del Sankey, marcas de los ejes y etiquetas.

**(b) Codificación de categóricas — problema de tipo.** Los algoritmos numéricos no saben qué hacer con la cadena `"Turbina"`. Hay dos formas de convertirla, y el interruptor **One-Hot** elige entre ellas:

- **Label Encoding** (por defecto): a cada categoría se le asigna un entero (`Turbina → 0`, `Bomba → 1`, `Compresor → 2`). Es compacto, pero **introduce un orden y una distancia falsos**: matemáticamente sugiere que Compresor > Bomba > Turbina y que la distancia Turbina–Compresor es el doble de Turbina–Bomba, lo cual es falso. Para un árbol de decisión da igual (sólo hace comparaciones); para cualquier cosa basada en distancias, no.
- **One-Hot Encoding**: una columna binaria por categoría (`equipo_es_Turbina`, `equipo_es_Bomba`, …), con un 1 en la que corresponda. No inventa orden ninguno, pero multiplica el número de columnas. Por eso está limitado a **12 categorías**; por encima, el código avisa y usa Label Encoding para esa columna.

Dos precauciones más: el mapeo categoría→código se aprende **sólo con entrenamiento**, y existe una categoría `__DESCONOCIDO__` para los valores que sólo aparecen en validación (si no, la validación estaría definiendo parte del esquema de codificación: leakage). Y, sobre todo, se conserva el **texto original** de cada fila en `CategoricalText` antes de sobrescribirlo con el código; sin esa copia, un diagrama de Sankey —cuyo único propósito es mostrar flujos entre categorías— sólo podría etiquetar sus nodos con números enteros.

### 3.12 La variable objetivo (*target*)

El desplegable **Target column** marca cuál es la columna que se querría predecir. No entrena ningún modelo por sí misma; lo que hace es cambiar el trato que recibe esa columna en el resto del pipeline:

- Es la columna sobre la que se mide el **desequilibrio de clases** y sobre la que actúa el rebalanceo (sin objetivo, la opción de desequilibrio no tiene sentido y no se aplica).
- **Queda excluida de la normalización Z-score**: la etiqueta se deja como está.
- Se excluye de las variables usadas por SMOTE para interpolar (interpolar la etiqueta destruiría la clase que se pretende generar).

La comparación del nombre es **insensible a mayúsculas**, igual que la del identificador y la fecha: un usuario que escribe `Faulty` para una columna llamada `faulty` obtenía antes, silenciosamente, el comportamiento contrario al que pedía.

### 3.13 Desequilibrio de clases

Sale de la Parte 4 de los apuntes, la que ellos mismos marcan como la más importante. El problema: si el 99 % de las filas son de la clase "no fraude", un modelo que responda siempre "no fraude" acierta el 99 % de las veces y es completamente inútil. La *accuracy* deja de ser una métrica informativa.

Cuatro estrategias, en el desplegable **Imbalance**:

| Opción | Qué hace | Matemática | Coste |
|---|---|---|---|
| **Undersampling** | Elimina filas de la clase mayoritaria | Se conservan `round(n_min / ratio)` filas mayoritarias elegidas al azar | Tira datos reales |
| **Oversampling** | Duplica filas de la minoritaria | Se añaden copias hasta `round(n_max · ratio)` | Repite información: riesgo de sobreajuste a esas filas concretas |
| **SMOTE** | Genera filas sintéticas nuevas | Interpolación (abajo) | Inventa datos, pero no repetidos |
| **Class weights** | No toca ninguna fila | `w_c = N / (k · n_c)` | Ninguno; requiere que el modelo acepte pesos |

**SMOTE** (*Synthetic Minority Over-sampling Technique*) merece el detalle porque es el único que hace verdadera geometría. Para crear una fila nueva:

1. Se elige al azar una fila minoritaria **a**.
2. Se busca su **vecino más cercano** dentro de la propia clase minoritaria, con distancia **euclídea** sobre las columnas numéricas (excluidas identificador, fecha y objetivo): `d(a,b)² = Σⱼ (aⱼ − bⱼ)²`.
3. Se genera un punto **en el segmento** que los une, con `t ~ U(0,1)`:

   ```
   x_nuevo = x_a + t · (x_b − x_a)
   ```

4. La nueva fila recibe la etiqueta de la clase minoritaria.

Es decir: SMOTE no copia, **rellena el interior de la envoltura convexa local** de la clase minoritaria, y por eso amplía la región que el modelo considera "minoritaria" en lugar de limitarse a reforzar puntos concretos. El vecino se elige por cercanía y no al azar precisamente para que el segmento no atraviese zonas donde no hay datos de esa clase.

**Los pesos de clase** se calculan siempre (aunque se elija otro método), con la fórmula estándar `w_c = N / (k · n_c)`, donde `N` es el total de filas de entrenamiento, `k` el número de clases y `n_c` las filas de la clase `c`. Así, la clase rara recibe un peso mayor exactamente en proporción a lo rara que es, y el error cometido sobre ella cuenta más.

**Regla crítica, y está implementada**: el rebalanceo se aplica **sólo al conjunto de entrenamiento**. La validación se deja intacta. Si rebalanceas la validación, estás evaluando el modelo sobre una distribución que no existe en la realidad y la evaluación deja de significar nada. Además, todas las filas inventadas se registran en `SyntheticRows` y se excluyen de cualquier diagnóstico que **describa el fichero** (señaladamente la detección de outliers), porque son material de entrenamiento legítimo pero **no son observaciones**.

### 3.14 Imputación por columna

La heurística automática decide bien en general, pero el usuario puede saber algo del dominio que el fichero no dice. La sección **PER-COLUMN IMPUTATION** permite fijar el método de una columna concreta, y el resto sigue con el comportamiento por defecto. Las opciones por columna son las mismas del enum `ImputationMethod`:

| Opción | Comportamiento |
|---|---|
| `HeuristicaAutomatica` | Media o mediana según asimetría/outliers, más refinado con Random Forest |
| `SoloMedia` | Siempre la media, sin refinado |
| `SoloMediana` | Siempre la mediana, sin refinado |
| `SoloRandomForest` | Fuerza el refinado predictivo en esa columna |
| `EliminarFilas` | Listwise para esa columna, ignorando el umbral automático y la clasificación |

Los *overrides* se guardan en una lista y se consultan con `GetEffectiveImputationMethod(columna)`; cambiar uno dispara un reprocesado completo del fichero.

### 3.15 El informe de calidad

`GenerateReport()` produce un texto que recorre: filas originales vs. finales con el desglose de qué se borró y por qué; columnas originales vs. finales con la lista de eliminadas; por cada columna, tipo, porcentaje de nulos, clasificación MCAR/MAR/MNAR y método de imputación realmente aplicado; outliers por columna; recuento de celdas imputadas por media, por mediana y por moda, y cuántas columnas refinó el Random Forest; y el estado de normalización, codificación, división y rebalanceo con los pesos de clase resultantes.

El detalle metodológico: el informe dice expresamente que los porcentajes de nulos están medidos **sobre el fichero de origen**, no sobre la tabla final, porque entre medias se han borrado filas y rellenado huecos. Un informe que mezclara ambas mediciones sería engañoso.

### 3.16 Exactamente qué ve y toca el usuario

El panel de preprocesado (`Main_Menu.BuildPreprocessPanel()`) es un panel lateral construido enteramente por código, con estas seis secciones:

| Sección | Control | Tipo de control | Valores |
|---|---|---|---|
| TRANSFORMATIONS | Normalize (z-score, unitless) | **Toggle** | on/off (off por defecto) |
| TRANSFORMATIONS | One-Hot (one column per value) | **Toggle** | on/off (off = Label Encoding) |
| RANDOM FOREST | RF Trees | **Slider** | 5–100 (30) |
| RANDOM FOREST | RF Depth | **Slider** | 2–15 (6) |
| RANDOM FOREST | RF Min Leaf | **Slider** | 1–20 (5) |
| TARGET VARIABLE | Target column | **Desplegable** | "— none —" + todas las columnas del fichero |
| CLASS IMBALANCE | Imbalance | **Desplegable** | None / Undersampling / Oversampling / SMOTE / Class weights |
| MISSING VALUE IMPUTATION | Imputation type | **Desplegable** | Automatic / Simple / Predictive |
| MISSING VALUE IMPUTATION | Method | **Desplegable dependiente** | Automatic → "Automatic"; Simple → Mean / Median / Delete rows; Predictive → Random Forest |
| PER-COLUMN IMPUTATION | Column | **Desplegable** | las columnas del fichero cargado |
| PER-COLUMN IMPUTATION | Method | **Desplegable** | los cinco métodos del enum |

Tres comportamientos de la interfaz que son decisiones de diseño y no detalles menores:

1. **Cualquier cambio reprocesa el fichero entero.** No hay botón de "aplicar": el pipeline es rápido y determinista, así que el usuario ve el efecto de su decisión inmediatamente.
2. **Los deslizadores reprocesan con retardo (*debounce*) de 0,45 s.** Un `Slider` de Unity emite un evento en cada fotograma del arrastre; sin el retardo, arrastrar "RF Trees" de 5 a 100 lanzaría noventa reprocesados completos.
3. **Los controles se bloquean mientras se procesa**, y el desplegable de objetivo está desactivado hasta que hay un fichero cargado (no hay columnas que ofrecer).

El segundo desplegable de imputación **depende del primero**, y eso refleja la estructura conceptual de los apuntes: "Simple" (media/mediana/moda) frente a "Predictiva" (k-NN, Random Forest, MICE) son dos familias distintas, y "Automatic" es la opción en la que no hay nada que elegir porque la heurística decide por columna.

### 3.17 Cómo se validó la parte matemática

Toda la matemática del preprocesado se desarrolló con **Claude Code**, dirigido por nosotros, siguiendo el proceso que describe el apartado 3.11 del TFM: primero se investigaba la matemática de cada paso, después se comprobaba con Claude si era viable implementarla y se preparaba un prompt específico para ese paso, y por último se **contrastaba el resultado** con el esperado (apuntes de la asignatura, Orange y scikit-learn). La coincidencia con la referencia no se tomaba como prueba definitiva, pero cualquier discrepancia se tomaba como señal de que había que volver a los apuntes o a la fuente.

El material de partida de esos *prompts* no era genérico: antes de pedir cada implementación investigamos **cómo resuelve ese mismo punto una herramienta establecida**, principalmente Orange Data Mining (el widget *Preprocess* para imputación y normalización, *Data Sampler* para la división, *Feature Statistics* para los descriptivos) y, como referencia complementaria, scikit-learn. Ese comportamiento documentado se usaba como especificación en el *prompt*: el objetivo declarado era **que Data Lense hiciera lo mismo que Orange, pero automático e intuitivo para el usuario**, sin obligarle a montar el flujo de widgets ni a saber en qué orden aplicarlos.

Ese contraste dejó rastro concreto en el código, y los comentarios lo documentan:

- Paso de desviación típica poblacional (`n`) a **muestral (`n−1`)** en los tres sitios donde se calcula, por coherencia con Orange y scikit-learn.
- Bajada del umbral MAR de 0,5 a **0,3** desviaciones, con la justificación de Cohen.
- Endurecimiento de la heurística MNAR (de `skew > 1` y 10 % de nulos a `skew > 1,5` y 20 %, **más** la condición de que no se haya detectado MAR), tras comprobar la cantidad de falsos positivos.
- Corrección del *undersampling*, que calculaba el objetivo contra la clase mayoritaria y por tanto no eliminaba ninguna fila.
- Extensión del parámetro de ratio a los tres métodos de rebalanceo, no sólo a SMOTE.
- Uso del **vecino más cercano** en SMOTE, en lugar de un vecino aleatorio, que es lo que dice la formulación original de Chawla et al. (2002).
- Y, transversalmente, el endurecimiento de la regla de oro: mover a "sólo entrenamiento" un montón de cálculos que originalmente miraban todas las filas (límites de outliers, ratio de nulos que decide eliminar columna, asimetría del test MNAR, parámetros guardados de imputación).

---

## 4. Los trece visualizadores

### 4.1 Por qué exactamente estos trece

La elección no fue estética. El criterio fue: **que sean los gráficos que cualquiera reconoce**, porque el objetivo del proyecto es poder poner Data Lense al lado de Power BI o de Orange y comparar lo mismo, no enseñar un gráfico nuevo que nadie sabe leer. Si el gráfico es el mismo, la única variable que cambia entre las dos herramientas es el medio (pantalla plana frente a realidad aumentada), que es precisamente lo que se quiere evaluar.

Los trece salen de la intersección de tres listas: los visuales por defecto de Power BI, los widgets de visualización de Orange (que además aparecen en la Parte 6 de mis apuntes) y los gráficos que se usan en la fase de exploración de CRISP-DM.

| Visualizador | Equivalente en Power BI | Equivalente en Orange | Pregunta que responde |
|---|---|---|---|
| Distribución | Histograma / Columnas | *Distributions* | ¿Cómo se reparten los valores de una variable? |
| Distribución conjunta | Mapa de calor / Matriz | *Scatter Plot* (con densidad) | ¿Dónde se concentran dos variables a la vez? |
| Correlaciones | Matriz de correlación | *Correlations* | ¿Qué pares de variables se mueven juntos? |
| Red de correlaciones | Gráfico de red | *Network Explorer* | ¿Qué grupos de variables forman bloques? |
| Outliers | Dispersión con formato condicional | *Outlier Detection* / *Box Plot* | ¿Qué filas se salen de lo normal? |
| Calidad del dato | — (informe manual) | *Feature Statistics* | ¿De qué me puedo fiar en este fichero? |
| KPIs | Tarjeta / KPI | — | ¿Cuánto suma, cuánto vale de media? |
| Tendencia | Gráfico de líneas | *Line Plot* | ¿Cómo evoluciona en el tiempo? |
| Predicción | Línea con previsión | *Linear Regression* + *Predictions* | ¿Hacia dónde va, y con cuánta incertidumbre? |
| k-Means | Dispersión con leyenda de grupo | *k-Means* + *Scatter Plot* | ¿Hay grupos naturales? |
| Árbol de decisión | Árbol de descomposición | *Tree* + *Tree Viewer* | ¿Qué reglas separan las clases? |
| Sankey | Sankey (visual importado) | *Sankey* / *Sieve Diagram* | ¿Cómo fluye el volumen entre categorías? |
| Superficie 3D | — (limitado en 2D) | — | ¿Qué forma tiene una variable sobre dos ejes? |

Las dos últimas filas son las interesantes para defender el proyecto: la superficie 3D y, en menor medida, el Sankey son justamente los casos en que una pantalla plana obliga a proyectar y la realidad aumentada no.

### 4.2 La gramática común a los trece

Antes de ir uno a uno, todo lo que comparten:

**Selección de columnas por texto con autocompletado.** Ningún visualizador asume qué columnas usar: al abrirse muestra un panel con uno, dos o tres campos de texto. Según escribes, aparece una lista de sugerencias filtrada sobre las columnas del fichero (navegable con flechas, aceptable con Tab o Enter). Se eligió campo de texto con sugerencias en lugar de desplegable porque un CSV real puede tener decenas de columnas y un desplegable de 60 entradas es inmanejable.

**Validación antes de dibujar, con el mensaje en el propio panel.** El panel no deja continuar y explica por qué: columna inexistente o no numérica, columna repetida (*"se correlacionaría consigo misma con 1.0"*), columna constante (*"la correlación no está definida para una columna constante"*), columna binaria en una regresión (*"una recta que pase por ceros y unos predice números que la columna nunca puede tomar"*). Esto es deliberado: el gráfico imposible no se dibuja mal, directamente no se dibuja, y se dice por qué.

**Suelo de rejilla compartido** (`GridFloorDrawer`). Da referencia de escala y horizonte; sin él, un objeto flotando sobre una imagen no tiene profundidad legible. Cada visualizador le pide las dimensiones que necesita.

**Etiquetas con anti-solape** (`VisualizerUX.LabelDeclutterer`). El texto no vive en 3D: se proyecta la posición del ancla a coordenadas de pantalla y se dibuja sobre un lienzo 2D, para que se lea siempre de frente y al mismo tamaño. Cuando dos etiquetas caen encima, se separan por prioridad en lugar de ocultarse (la cabecera y las leyendas tienen prioridad máxima; después, las barras más llenas; después, lo más cercano a la cámara). Además, **sólo se etiquetan los elementos destacables** —las tres barras más altas, el máximo y el mínimo de la serie, los tres pares más correlacionados— porque etiquetar los cuarenta elementos convierte el gráfico en una mancha de texto.

**Paleta segura para daltonismo.** Se usa la paleta Okabe–Ito (azul `#0072B2` para negativo/bajo, bermellón `#D55E00` para positivo/alto) y, en las rampas ordenadas, **la luminancia crece con el valor**. Esto último es lo que hace que la escala siga leyéndose en escala de grises, con deuteranopia (≈ 5 % de los hombres) y en el contraste lavado de una imagen de cámara. Un semáforo verde/ámbar/rojo clásico tenía verde y ámbar a luminancia 0,64 y 0,65: distintos sólo en el eje rojo-verde, es decir, el mismo color para un deuteranope. Las rampas actuales van de 0,22 a 0,75. Y el morado del MNAR está separado en el eje azul-amarillo precisamente porque **no es un peldaño de la escala**, es una categoría aparte.

**Animación de entrada.** Todo aparece escalonadamente (las barras crecen desde el suelo, las esferas salen del centro, la superficie emerge en ola, la serie se dibuja de izquierda a derecha). No es decoración: escalonar por orden de índice deja ver el **orden** de los elementos, y crecer desde cero establece visualmente que la altura es la variable codificada.

**Interruptor "Dataset quality".** Casi todos los visualizadores llevan un toggle que superpone el panel de calidad del dato, para poder mirar un gráfico y comprobar a la vez cuánto de lo que se ve es dato observado y cuánto imputado.

**Zoom** (`VisualizacionOrbit`): rueda del ratón o pellizco, con límites entre 0,3× y 4× del tamaño original, y reinicio automático al cambiar de visualizador.

---

### 4.3 Distribución (histograma)

**Pregunta.** ¿Cómo se reparten los valores de una variable: simétrica, sesgada, bimodal, con cola?

**Matemática.** Se parte el rango en `k` intervalos iguales de anchura `(max − min)/k` y se cuenta cuántas filas caen en cada uno. La decisión que importa es `k`, porque con pocos intervalos se oculta la forma y con demasiados se ve ruido. Con el botón **Auto** se aplica la regla de **Freedman–Diaconis**:

```
h = 2·IQR / n^(1/3)          (anchura óptima de intervalo)
k = ⌈ (max − min) / h ⌉
```

Es la regla robusta estándar: usa el rango intercuartílico en lugar de la desviación típica, por lo que un valor extremo no la descuadra, y el `n^(1/3)` sale de minimizar el error cuadrático integrado esperado entre el histograma y la densidad real. Si el IQR es cero (columna muy repetitiva), se recurre a **Sturges**: `k = ⌈log₂ n⌉ + 1`.

Freedman–Diaconis asume muchas filas, así que se le imponen dos techos propios: nunca más barras que `√n`, y nunca más barras que valores distintos tenga la columna. Sin ellos pedía 79 barras para 20 filas, o 14 para una columna que sólo contiene 0 y 1. El resultado final se acota a [4, 20].

**Codificación visual.** Un cubo por intervalo; altura ∝ frecuencia; color por densidad; anchura al 98 % del paso, es decir **barras pegadas**, porque el eje X es continuo y el hueco entre barras es la convención de las categorías separadas, que no es lo que es un intervalo. Los intervalos vacíos conservan una baldosa de un color oscuro específico, claramente por debajo del extremo bajo de la rampa, para que "aquí no hay filas" no se lea como "aquí hay unas pocas".

**Qué toca el usuario.** Un campo de texto para la columna; una fila de botones **Bars: Auto / 6 / 10 / 14 / 20**; botones Analyze y Cancel. Se eligieron preajustes en lugar de una caja numérica libre porque un número arbitrario sólo invita a valores que el histograma no puede dibujar.

---

### 4.4 Distribución conjunta (mapa de calor 3D)

**Pregunta.** ¿Dónde se concentran *dos* variables a la vez? Es el histograma llevado a dos dimensiones.

**Matemática.** Rejilla de N×N celdas (7×7 por defecto) sobre los rangos de X y Z; se cuenta cuántas filas caen en cada celda. El problema clásico de una densidad conjunta es que suele estar dominada por una celda enorme: con escala lineal, todo lo demás queda plano. Por eso la altura y el color usan **escala logarítmica**:

```
t = log(1 + c) / log(1 + c_max)
```

El `1 +` evita el logaritmo de cero y hace que una celda con una fila valga más que una vacía. Con esta transformación, pasar de 1 a 10 filas ocupa el mismo espacio visual que pasar de 10 a 100, que es lo que permite ver la estructura de la cola y no sólo el pico.

**Codificación visual.** Un cubo por celda (altura y color por densidad), más una proyección plana del mismo mapa de calor sobre el suelo, para que la densidad siga siendo legible cuando las torres se tapan entre sí desde algún ángulo. La celda modal brilla. Se etiquetan las **tres celdas más pobladas** con su recuento, su porcentaje y los rangos exactos de ambas variables.

**Qué toca el usuario.** Dos campos de texto (columna X, columna Z) con autocompletado.

---

### 4.5 Correlaciones (matriz)

**Pregunta.** ¿Qué pares de variables se mueven juntos?

**Matemática.** Coeficiente de **correlación de Pearson** para cada par:

```
r = Σ(xᵢ − x̄)(yᵢ − ȳ) / √( Σ(xᵢ − x̄)² · Σ(yᵢ − ȳ)² )
```

Es la covarianza dividida por el producto de las desviaciones típicas, y por eso queda acotado en [−1, 1] y es adimensional: r = 1 es dependencia lineal creciente perfecta, r = 0 ausencia de relación **lineal** (ojo: no de relación; una parábola perfecta da r ≈ 0), r = −1 decreciente perfecta.

Dos consecuencias implementadas: como Pearson divide por las desviaciones típicas, una **columna constante** no tiene correlación definida —el panel lo rechaza con ese mensaje en lugar de dibujar un cero engañoso—; y como `r` es **simétrico**, sólo se etiqueta el triángulo superior.

**Codificación visual.** Una torre por celda de la matriz: altura = `|r|` en escala **lineal** (una correlación débil tiene que parecer débil; la versión anterior tenía un suelo de altura "para que se vieran las débiles" y dibujaba `|r| = 0,1` con un tercio de la altura máxima, que es mentir con el gráfico), color = signo y fuerza sobre la rampa azul–gris–bermellón. La diagonal se dibuja como baldosa plana oscura: `r = 1` consigo misma es trivial y no debe competir en altura con nada. Se etiquetan los **tres pares más fuertes**.

**Qué toca el usuario.** Un único campo donde se escriben las columnas **separadas por comas**.

---

### 4.6 Red de correlaciones (grafo dirigido por fuerzas)

**Pregunta.** La matriz dice pares; la red dice **bloques**: ¿qué conjuntos de variables forman familias?

**Matemática.** Dos partes. Primero, la misma matriz de Pearson. Segundo, una **disposición dirigida por fuerzas** (*force-directed layout*), que es una simulación física cuyo equilibrio codifica la estructura del grafo:

- **Repulsión** entre todos los nodos, tipo Coulomb: `F ∝ k_r / d²` en la dirección que los separa (evita que todo se amontone).
- **Atracción** entre nodos correlacionados por encima del umbral: `F ∝ k_a · r² · d`, tipo muelle de Hooke, con la fuerza **proporcional a r²** para que las correlaciones fuertes tiren mucho más que las medias.
- **Atracción al centro** en el plano horizontal, para que el grafo no se disperse.
- **Muelle de altura** que devuelve cada nodo a su altura de reposo.
- **Amortiguamiento** de 0,85 por paso, que es lo que hace que el sistema converja en lugar de oscilar indefinidamente.

Se ejecutan 120 pasos antes de mostrar nada, para que el usuario vea el equilibrio y no el transitorio. El resultado es que **la distancia en el espacio se convierte en una medida de independencia**: los bloques de variables relacionadas se agrupan solos.

**Codificación visual.** Esfera por columna; cilindro por arista, con grosor y opacidad ∝ `|r|` y color por signo. Sólo se dibujan las aristas por encima del umbral, porque un grafo completo de 10 nodos tiene 45 aristas y no se lee.

**Qué toca el usuario.** Un campo de columnas separadas por comas y, ya en la visualización, un panel con **cuatro botones de umbral (0,15 / 0,30 / 0,50 / 0,70)** y un contador que dice cuántas aristas quedan con cada uno. Poder mover el umbral en vivo es justamente lo que enseña que un grafo de correlaciones es una familia de grafos, no uno solo.

---

### 4.7 Outliers

**Pregunta.** ¿Qué filas se salen de lo normal, cuántas son y cómo de lejos están?

**Matemática.** La detección es la del `DataProcessor` (IQR con k = 1,5 unido a |z| > 3, calculada sólo sobre filas de entrenamiento reales). Lo interesante aquí es el **eje vertical**, porque es un problema puro de visualización: si un solo valor extremo define la escala, todo lo demás se aplasta contra el suelo y el gráfico deja de informar.

La solución es un **eje partido en tres tramos**:

- una **banda inferior** para la cola baja (valores por debajo del bigote inferior),
- un **tramo central** para los valores dentro de los bigotes,
- una **banda superior** para la cola alta.

Cada banda tiene su propia escala, y las costuras están marcadas en el eje con una etiqueta que dice el valor exacto del bigote y advierte de que ahí cambia la escala. La cabecera lo declara también: sin esa advertencia, el dibujo se leería como una escala lineal única.

Dentro de cada banda, la altura no es la posición lineal del valor, sino una **mezcla entre la escala de valor y la escala de rango**:

```
altura = Lerp( posición_lineal, posición_por_rango, verticalSpread )
```

con `verticalSpread = 0,65` por defecto. La razón es la misma que la del logaritmo en el mapa de calor: en una columna sesgada, la escala lineal apila todas las filas normales en una línea y todos los outliers en otra. La escala por rango da a grupos de filas del mismo tamaño la misma separación vertical, de modo que el reparto se ve; mezclar ambas conserva parte de la información de magnitud. Los empates comparten altura exacta (los valores repetidos no se abren en abanico), y el tramo central se mide sobre el **recorrido real que ocupan los valores dentro de los bigotes**, no sobre el recorrido de los bigotes, para no gastar altura en escala vacía.

**Codificación visual.** Una esfera por fila colocada en rejilla —y la cabecera avisa de que la posición en la rejilla es **orden de fila, no un valor**, para que nadie lea estructura donde no la hay—; altura = valor según el eje partido; color = rampa azul→verde para los normales y rojo emisivo para los outliers, que además se dibujan 1,9 veces más grandes. Al pasar el puntero se resalta una fila y se atenúan las demás, con una etiqueta que muestra sus valores.

**Qué toca el usuario.** Un campo para la columna a analizar, otro opcional con columnas separadas por comas para enriquecer la etiqueta del ratón, y ya en la visualización un **toggle "Only outliers"** que hace desaparecer la nube normal y recoloca los outliers en una rejilla propia, más grandes y más separados, aprovechando el suelo que queda libre.

---

### 4.8 Calidad del dato

**Pregunta.** Antes de fiarme de ningún gráfico: ¿de qué me puedo fiar en este fichero?

**Matemática.** Deliberadamente trivial: `calidad = 1 − fracción de celdas ausentes` por columna, medida sobre el fichero de origen. Lo que aporta valor no es la fórmula sino **qué se muestra junto a ella**: el tipo detectado de la columna, la clasificación MCAR/MAR/MNAR, el método de imputación realmente aplicado y el recuento de outliers.

**Codificación visual.** Una torre por columna, altura ∝ calidad, color por umbrales (≥ 85 % "bueno", ≥ 60 % "aviso", por debajo "malo") con la rampa de luminancia creciente descrita en 4.2, y el morado reservado para MNAR. Panel flotante con las métricas globales del conjunto.

**Qué toca el usuario.** Nada: es el único visualizador sin panel de columnas, porque siempre describe el fichero entero. Se abre desde el menú, o superpuesto desde cualquier otro visualizador con el toggle "Dataset quality".

---

### 4.9 KPIs

**Pregunta.** Los cuatro números que se piden siempre de una columna.

**Matemática.** Por columna: **suma**, **media**, **máximo** y **mínimo**. Si se introducen exactamente dos columnas, se añade su **ratio** (suma de la primera / suma de la segunda).

Dos detalles que parecen menores y no lo son. Primero: los KPIs se calculan sobre `GetDisplayValues()`, es decir, sobre las **unidades originales**, nunca sobre los valores estandarizados — la suma de Z-scores es siempre ≈ 0 y una tarjeta de KPI que muestre eso no informa de nada. Segundo: al escalar las esferas, **cada KPI compite en tamaño sólo con los de su mismo tipo**; una suma y una media son magnitudes distintas y compararlas por tamaño sería un sinsentido.

**Codificación visual.** Una esfera por KPI, dispuestas en arco; el radio codifica el valor relativo dentro de su tipo, con dos topes: una fracción del hueco disponible entre vecinas (para que al añadir columnas las esferas se encojan en vez de solaparse) y un máximo absoluto. Si se define un objetivo para una columna, el color pasa a verde o rojo según se alcance.

**Qué toca el usuario.** Un campo de columnas separadas por comas. Los objetivos se configuran en el Inspector.

---

### 4.10 Tendencia

**Pregunta.** ¿Cómo evoluciona una variable a lo largo del tiempo?

**Matemática.** Tres pasos, y el primero es el que hace que el gráfico sea honesto:

1. **Ordenación cronológica real.** Las filas **no** están en el orden del fichero después del pipeline: la deduplicación por versión reagrupa, y el rebalanceo reconstruye la lista como entrenamiento-primero-validación-después. Dibujar la serie recorriendo el array por índice equivale a dibujar una permutación arbitraria. `GetChronologicalOrder()` ordena por la columna de fecha —con el índice original como desempate, para que las fechas iguales conserven el orden del fichero— y **devuelve `null` si menos del 80 % de los valores son fechas parseables**. En ese caso el eje X es orden de fila, y la cabecera lo dice literalmente: *"X = row order (no usable date column: not a time axis)"*.
2. **Remuestreo por cubos.** Si hay más filas que `maxRenderPoints` (120), se promedian por cubos consecutivos. Cinco mil puntos en metro y medio de ancho son una mancha, no una serie.
3. **Escala robusta P5–P95** en vez de mínimo–máximo, para que un pico aislado no aplaste el resto, e **interpolación coseno** entre puntos para que la cinta fluya en curvas en lugar de zigzag. La interpolación es sólo estética y no crea datos: los puntos originales siguen siendo los vértices.

**Codificación visual.** Cinta (`LineRenderer`) con degradado azul→verde según la altura, más dos esferas marcando el máximo y el mínimo con su valor. Se dibuja progresivamente de izquierda a derecha.

**Qué toca el usuario.** Un campo de texto para la columna.

---

### 4.11 Predicción

**Pregunta.** ¿Hacia dónde va la serie, y con cuánta incertidumbre?

**Matemática.** Regresión lineal simple por **mínimos cuadrados ordinarios** del valor contra su posición:

```
pendiente  b = (n·Σxy − Σx·Σy) / (n·Σx² − (Σx)²)
ordenada   a = (Σy − b·Σx) / n
```

Se calculan además los dos números sin los cuales una extrapolación no se puede interpretar:

- **R²** = `1 − SS_res/SS_tot`: qué fracción de la variación explica la recta. Sin él, extrapolar ruido puro tiene exactamente el mismo aspecto que extrapolar una tendencia real.
- **RMSE** con `n − 2` grados de libertad (una recta consume dos), no con `n`: con pocos puntos, dividir por `n` subestima la dispersión que la banda tiene que mostrar.

Y la **banda de confianza** es un intervalo de predicción de verdad:

```
se(x) = RMSE · √( 1 + 1/n + (x − x̄)² / Sxx )
banda = ± 1,96 · se(x)
```

Los tres términos bajo la raíz tienen significado propio: el `1` es la variabilidad de una observación nueva alrededor de la recta; el `1/n` es la incertidumbre de la altura estimada; y `(x − x̄)²/Sxx` es la incertidumbre de la **pendiente**, que es lo que hace que la banda se abra al alejarse del centro de los datos — la razón real por la que una previsión se vuelve más vaga cuanto más lejos mira. La versión anterior usaba `rmse · (1 + i·0,08)`: una cuña del 8 % por paso, inventada, que no dependía ni del tamaño de la muestra ni de la dispersión del eje X, y por tanto no era un intervalo en ningún sentido estadístico.

Un detalle de coherencia: cuando hay remuestreo por cubos, los residuos se miden contra **las filas originales**, no contra las medias de los cubos. Promediar destruye varianza, y medir el RMSE contra las medias producía bandas demasiado estrechas precisamente en los ficheros grandes.

El panel avisa si la columna elegida es **binaria**: trazar una recta a través de ceros y unos y prolongarla produce previsiones de valores fraccionarios que la variable no puede tomar.

**Codificación visual.** Cinta histórica azul→verde; cinta de predicción naranja que arranca exactamente donde acaba la histórica; dos cintas finas delimitando la banda. Si la banda se sale del área dibujable, se recorta y se advierte.

**Qué toca el usuario.** Un campo para la columna y un campo para el número de puntos a predecir (por defecto, el 30 % de la longitud histórica).

---

### 4.12 k-Means

**Pregunta.** ¿Hay grupos naturales en los datos, sin que nadie diga cuáles son? Es la Parte 5 de los apuntes: aprendizaje **no supervisado**.

**Matemática.** Algoritmo de Lloyd, con un paso previo imprescindible:

0. **Estandarizar cada columna** (media 0, desviación 1). Sin esto, la columna con números mayores domina la distancia euclídea y las demás no pintan nada — es exactamente el motivo por el que existe la normalización, aplicado aquí de forma local para no depender del interruptor global.
1. Elegir `k` centroides iniciales (filas al azar, semilla fija 42).
2. **Asignación**: cada punto al centroide más cercano según `d² = Σⱼ (xⱼ − cⱼ)²`. Se usa la distancia al cuadrado porque la raíz no cambia el orden y ahorra el cálculo.
3. **Actualización**: cada centroide pasa a ser la media de los puntos asignados.
4. Repetir 2–3 hasta que ninguna asignación cambie (o 100 iteraciones).

El algoritmo minimiza la **inercia** (suma de distancias al cuadrado de cada punto a su centroide). Converge siempre, pero a un mínimo local que depende de la inicialización; de ahí la semilla fija, que garantiza reproducibilidad (no optimalidad). Un centroide que se queda sin puntos se reubica en un punto al azar —si no, ese grupo desaparecería del dibujo— y al final hay una garantía adicional: si algún grupo sigue vacío, se le cede un punto del grupo más grande.

`DescribeClusters` genera además una descripción legible por grupo: para cada variable se ordenan los `k` centroides y se etiqueta el suyo como **low / medium / high**, produciendo frases del tipo *"temperature high, vibration low, pressure medium"*. Eso convierte un gráfico de colores en algo que se puede contar en palabras.

**Codificación visual.** Tres ejes = tres columnas elegidas; una esfera por fila coloreada por grupo. Dos decisiones de escala propias: los ejes se recortan entre percentiles (5 % por defecto) en vez de mínimo–máximo, pero los valores fuera de ese rango **no se aplastan contra la pared**, sino que se comprimen en un margen adicional; y las esferas de los grupos pequeños se dibujan algo más grandes (hasta 2,5×) para que un grupo de 12 filas no desaparezca al lado de uno de 3.000.

**Qué toca el usuario.** Tres campos de columna (X, Y, Z) y una caja para **K** (entre 2 y 10).

---

### 4.13 Árbol de decisión

**Pregunta.** ¿Qué reglas simples separan las clases? Es el modelo interpretable por excelencia, y por eso merece verse entero.

**Matemática.** Árbol de clasificación binario con criterio **Gini**. La impureza de un nodo es:

```
Gini = 1 − Σ_c p_c²
```

donde `p_c` es la proporción de la clase `c` en el nodo. Vale 0 cuando todas las filas son de la misma clase (nodo puro) y es máxima cuando están repartidas por igual. Su interpretación probabilística: es la probabilidad de equivocarse si etiquetas una fila al azar según la distribución del propio nodo.

Para cada variable y cada umbral candidato se calcula la **ganancia**:

```
ganancia = Gini(padre) − (n_izq/n)·Gini(izq) − (n_der/n)·Gini(der)
```

y se elige el corte que la maximiza. El barrido está implementado de forma eficiente: se ordena una vez por variable y se recorren los umbrales manteniendo los recuentos por clase incrementalmente, lo que da `O(n log n + n·C)` por variable en lugar de recalcular la impureza en cada punto de corte. Los umbrales se colocan en el punto medio entre dos valores consecutivos distintos.

Criterios de parada: profundidad máxima alcanzada, menos de `minSamples` (10) filas, nodo puro, o ganancia ≤ 0. Cada hoja predice la clase mayoritaria y guarda su **confianza** (proporción de esa clase en la hoja). Se calcula además la **exactitud** del árbol sobre los datos.

Una comprobación previa importante: si la columna objetivo tiene más de `maxTargetClasses` (20) valores distintos, se **rechaza** con un mensaje. Un árbol clasifica; una columna continua produciría una clase por fila.

**Codificación visual.** Los nodos internos son esferas con su condición (`variable ≤ umbral`), las hojas son cubos con la clase predicha y la confianza, y las ramas son líneas cuyo **grosor es proporcional al número de muestras** que pasan por ellas: se ve de un vistazo cuál es el camino principal y cuál la rama residual. La profundidad se limita a 5 porque el número de hojas se duplica en cada nivel y a partir de ahí la fila de hojas es más ancha de lo que cabe en pantalla.

**Qué toca el usuario.** Un campo para la columna objetivo, otro opcional para las variables predictoras (vacío = todas las numéricas) y **una fila de botones para la profundidad, 1 a 5**. Se eligieron botones en lugar de caja de texto porque los cinco valores posibles caben, y así se elimina la posibilidad de escribir un número inválido.

---

### 4.14 Sankey / flujo de datos

**Pregunta.** ¿Cómo se reparte el volumen entre las categorías de una variable y las de otra?

**Matemática.** Se construye la **matriz de flujo**: para cada fila del fichero se toma la categoría de origen y la de destino, y se acumula un peso en la celda `(origen, destino)`. El peso es el valor absoluto de una columna numérica si se indica una, o simplemente 1 (recuento de filas) si no. Luego:

- El **total de un nodo** es la suma de sus flujos, y su altura se dibuja **relativa al nodo mayor** del diagrama (`total/total_max`). Merece mención porque la versión anterior usaba `0,08 + total/1000 · 0,12`: una función absoluta con un 1000 fijo, que dejaba todos los nodos en el suelo cuando los totales eran cientos y todos saturados cuando eran decenas de miles. En un Sankey el nodo **es** la suma de sus flujos, así que sólo puede medirse contra los demás nodos.
- El **grosor de cada tubo** es **proporcional** al flujo (`radio = radio_max · flujo/flujo_max`), no una interpolación entre un mínimo y un máximo, porque "anchura = cantidad" es toda la gramática de un Sankey: un flujo del 1 % no puede dibujarse con el 26 % de la anchura máxima. El radio mínimo es sólo un suelo de visibilidad.
- Se limita a las **8 categorías principales por lado**, y cuando se recorta se dice explícitamente en la cabecera cuántas categorías se ocultaron y **qué porcentaje del peso total sigue en pantalla**.

Los tubos son **curvas de Bézier cuadráticas** que se elevan entre las dos capas, y llevan partículas animadas que las recorren para indicar la dirección del flujo (en un Sankey plano la dirección se lee por la posición izquierda-derecha; en 3D hace falta reforzarla).

Un detalle que conecta con el preprocesado: las etiquetas de los nodos se leen de `GetCategoryLabel()`, es decir, del **texto original**. Como la codificación de categóricas está activada por defecto, leer la celda directamente daba nodos llamados "0", "1" y "2".

**Qué toca el usuario.** Tres campos: columna de origen, columna de destino y columna de peso (opcional; vacío = contar filas), más el botón **Build flow**.

---

### 4.15 Superficie 3D

**Pregunta.** ¿Qué forma tiene una variable en función de otras dos? Es el caso que mejor justifica el medio: una superficie en una pantalla plana obliga a proyectar; en realidad aumentada se rodea con el cuerpo.

**Matemática.**

1. **Rejilla N×N** sobre los rangos de X y Z (N = 10, 20 o 30 elegible; hasta 48 en el Inspector).
2. Cada fila se asigna al **vértice más cercano** con `round(t·(N−1))`, no por truncamiento: truncar desplazaba cada muestra media celda hacia el origen y dejaba sistemáticamente vacías la última fila y la última columna de la rejilla.
3. Cada celda toma la **media** de la variable de altura de las filas que le corresponden.
4. Las celdas sin datos se rellenan por interpolación con sus vecinas, pero se marcan como **no conocidas** en un array aparte.
5. **Suavizado**: media 3×3 sobre los vecinos, de 0 a 4 pasadas (2 por defecto), **contando sólo celdas conocidas**. Si las celdas de relleno participaran, una celda medida junto a una zona vacía quedaría arrastrada hacia un número que ninguna fila produjo — y podría acabar etiquetada como el pico o el valle de la superficie, en las unidades reales de la variable.
6. **Reescalado al recorrido real de las celdas conocidas**, y **después** de suavizar. Dividir por el máximo (que es lo que se hacía antes) dejaba la superficie de un solo color: la media de una variable en cada celda se sitúa en una banda estrecha y alta, nunca cerca de cero; en el fichero de ejemplo la rejilla sólo recorría t = 0,36 a 0,75, así que la rampa de color nunca salía de su tercio superior.

Si la superficie es genuinamente plana, se dibuja plana y en el centro de la rampa: estirar un recorrido de casi nada a [0, 1] renderizaría el ruido de redondeo como relieve.

**Codificación visual.** Malla generada por código con color por altura (rampa de luminancia creciente), wireframe encima ligeramente elevado para evitar *z-fighting*, animación de emergencia en ola y etiquetas en el pico y el valle — **nunca sobre una celda de relleno**, porque no son datos.

**Qué toca el usuario.** Tres campos (X, Z y la variable de altura), botones de **resolución 10 / 20 / 30**, y en el Inspector la verticalidad, el suavizado y el modo sólo-wireframe.

---

### 4.16 Resumen: qué codifica cada gráfico

| Visualizador | Posición | Altura / tamaño | Color | Grosor |
|---|---|---|---|---|
| Distribución | intervalo | frecuencia | densidad | — |
| Distribución conjunta | celda (X, Z) | log-densidad | log-densidad | — |
| Correlaciones | par (i, j) | \|r\| | signo y fuerza de r | — |
| Red de correlaciones | equilibrio de fuerzas | — | signo de r | \|r\| |
| Outliers | orden de fila | valor (eje partido + rango) | normal / outlier | — |
| Calidad | columna | % de datos válidos | umbral de calidad / MNAR | — |
| KPIs | arco | valor dentro de su tipo | tipo de KPI u objetivo | — |
| Tendencia | tiempo | valor | altura | — |
| Predicción | tiempo | valor | histórico / previsión | — |
| k-Means | tres variables | tamaño del grupo | grupo asignado | — |
| Árbol | nivel del árbol | — | clase predicha | nº de muestras |
| Sankey | capa origen/destino | total del nodo | categoría | volumen del flujo |
| Superficie | plano (X, Z) | media de Y | altura | — |

### 4.17 Validación cruzada de la parte estadística de los visualizadores

El mismo método del apartado 3.17 se aplicó a los trece visualizadores: la estadística de cada uno se implementó con **Claude Code** y se revisó comparándola con cómo resuelve ese mismo gráfico una herramienta establecida (Orange, Power BI, y matplotlib/seaborn para los convenios de histograma y de banda de regresión).

Las correcciones que salieron de ese contraste son, casi todas, del mismo tipo: **codificaciones visuales que no eran proporcionales a la magnitud que decían representar**. Merece la pena listarlas porque son justo los errores que un gráfico oculta bien:

- La altura de la matriz de correlaciones tenía un suelo que dibujaba `|r| = 0,1` mucho más alto de lo que le correspondía.
- El grosor de los tubos del Sankey era una interpolación entre un mínimo y un máximo, no una proporción.
- La altura de los nodos del Sankey era una función absoluta con una constante de 1000 escrita a mano.
- La banda de predicción era una cuña del 8 % por paso en lugar de un intervalo de predicción.
- El RMSE se calculaba con `n` en lugar de `n − 2`, y contra las medias de los cubos en lugar de contra las filas.
- La superficie 3D se escalaba dividiendo por el máximo, lo que la dejaba de un solo color.
- La serie temporal y la predicción se dibujaban contra el orden del array, que después del pipeline es una permutación arbitraria y no el tiempo.
- El histograma no acotaba Freedman–Diaconis y pedía 79 barras para 20 filas.
- Y, transversalmente, las rampas verde/ámbar/rojo eran isoluminantes y quedaban separadas sólo en el eje rojo-verde: invisibles para un deuteranope y en escala de grises.

---

## 5. Limitaciones conocidas

Por honestidad metodológica, y porque son las preguntas que cabe esperar:

- **La heurística MNAR es una sospecha, no una prueba.** Es imposible demostrar MNAR sólo con los datos observados, y el informe lo llama así expresamente.
- **La correlación de Pearson sólo mide relación lineal.** Una relación cuadrática perfecta da `r ≈ 0`, y la red de correlaciones no la vería.
- **k-Means asume grupos aproximadamente esféricos y de tamaño similar**, y depende de la inicialización. La semilla fija garantiza reproducibilidad, no optimalidad.
- **El árbol se entrena y se evalúa sobre los mismos datos** en el visualizador: la exactitud que muestra es de entrenamiento y es optimista. Se muestra para interpretar la estructura, no para estimar rendimiento.
- **La predicción es una regresión lineal simple**: no modela estacionalidad ni autocorrelación. Cuando `R²` es bajo, la banda sale ancha precisamente para señalarlo.
- **La precisión métrica del camino ArUco depende de una calibración de cámara real.** Derivar los intrínsecos del campo de visión declarado es una aproximación razonable, no una calibración.
