# TODO lo que hay en tus apuntes, explicado facilísimo

> He revisado las 288 capturas del documento (todas, una por una o con lectura automática de texto) más todo el texto que habías escrito. Este documento junta TODO. Está escrito como si no supieras nada de esto — cada cosa lleva su "esto es..." y su "esto sirve para...".

---

# PARTE 0 — El paisaje general (para que sepas dónde estás parado)

### ¿Qué es la Ciencia de Datos?
**Esto es:** un campo que junta matemáticas + estadística + conocimiento del negocio para sacarle información útil a los datos.
**Sirve para:** convertir datos en bruto (números sueltos, tablas) en decisiones. Piensa en ello como "ser detective con números": tienes pistas (datos) y quieres llegar a una conclusión (información valiosa).

### ¿Qué es la Inteligencia Artificial (IA)?
**Esto es:** máquinas que hacen tareas que normalmente necesitan inteligencia humana (entender, razonar, decidir, aprender).
**Sirve para:** automatizar cosas que antes solo podía hacer una persona pensando.

Un dato de examen fácil: la definición de "inteligencia" según la RAE que usa el profesor es **"la facultad de la mente que permite aprender, entender, razonar, tomar decisiones y formarse una idea de la realidad."**

**Muy breve historia (por si preguntan fechas sueltas):**
- 1936-1950 → Alan Turing plantea las bases teóricas y el famoso "test de Turing".
- 1956 → Se acuña el término "Inteligencia Artificial" en un workshop en Dartmouth College (McCarthy, Minsky, Rochester, Shannon).
- 1959 → Rosenblatt crea el Perceptrón (la primera "neurona artificial" que aprende).
- 1997 → Deep Blue le gana al ajedrecista Gari Kaspárov.
- 2000s en adelante → LLMs (modelos de lenguaje, como el que te está escribiendo esto) y GANs.

**IA débil vs. IA fuerte** (pregunta típica de examen conceptual):
- **IA débil / aplicada** — **Esto es:** una máquina que SIMULA que razona, pero no "entiende" de verdad. Es la que existe hoy (todo lo que usas: Siri, Spotify, ChatGPT...).
- **IA fuerte / robusta** — **Esto es:** una máquina con capacidad cognitiva real, como la de un humano (sentimientos, imaginación...). **No existe todavía**, solo en ciencia ficción.

**Las 4 formas de definir si algo "es inteligente" (Russell y Norvig):**
1. **Actuar como humanos** → si no distingues si hablas con una máquina o una persona, es inteligente (test de Turing).
2. **Actuar racionalmente** → no importa cómo lo haga, solo que consiga el objetivo.
3. **Razonar como humanos** → importa el proceso de pensar, no solo el resultado.
4. **Razonar racionalmente** → seguir reglas de la lógica correctas, aunque no sea como piensa una persona.

**Ramas de la IA** (para que sepas de qué habla cada palabra suelta):
- **Machine Learning (ML)** → la máquina aprende de datos en vez de que le programen reglas.
- **Deep Learning** → un tipo de ML que usa redes neuronales con muchas capas.
- **Visión artificial** → que la máquina "entienda" imágenes.
- **Realidad aumentada/virtual/mixta** → mezclar mundo real y digital.
- **Sistemas expertos** → reglas fijas hechas por expertos humanos (no aprenden solos).
- **Robótica** y **Agentes inteligentes** → máquinas que actúan físicamente o digitalmente por su cuenta.

**Aplicaciones que ya usas sin darte cuenta:** asistentes de voz (Siri), teclado predictivo, recomendaciones (Amazon, Spotify), mapas/rutas, filtros de spam.

### ¿Qué es el Machine Learning (ML), tal cual lo define el libro de clase?
Definición completa (Chip Huyen) simplificada: **"El ML es un método para aprender a partir de datos que ya existen, encontrar patrones en ellos, y usar esos patrones para predecir cosas sobre datos que todavía no has visto."**

4 ingredientes que tiene que cumplir para que sea ML de verdad:
1. **Aprender** — no vale con guardar/consultar datos como una base de datos normal.
2. **Datos existentes** — sin datos, no hay ML.
3. **Predicciones** — el objetivo final siempre es predecir algo.
4. **Datos desconocidos** — tiene que funcionar con cosas nuevas que nunca vio, no solo con lo que ya conoce.

Además funciona mejor cuando la tarea es **repetitiva** (con patrones que se repiten muchas veces) y es más rentable cuanto mayor es la **escala** (cuantas más predicciones hagas, más se amortiza la inversión inicial).

### ¿Cuándo NO conviene usar Machine Learning? (pregunta de examen muy probable, tipo "verdadero/falso")
- Cuando **no es ético** hacerlo.
- Cuando una **solución más sencilla** (unas reglas simples de toda la vida) ya funciona igual de bien.
- Cuando **un solo error de predicción puede ser catastrófico** (ej. sistemas médicos críticos donde el riesgo es demasiado alto).
- Cuando **no es rentable** (cuesta más montarlo que lo que se gana con ello).

### Deep Learning vs Machine Learning "clásico" — la diferencia en una frase
- **ML clásico:** una persona tiene que decirle a la máquina qué características mirar (feature extraction manual) y luego el algoritmo aprende con esas características.
- **Deep Learning:** la propia red neuronal aprende sola qué características son importantes, sin que nadie se lo diga. Sirve sobre todo para tareas complejas como reconocer voz o identificar imágenes.

### Business Analytics 360° — la pirámide de los 4 niveles
| Nivel | Pregunta que responde | Ejemplo |
|---|---|---|
| Descriptiva | "¿Qué ha pasado?" | Dashboards, KPIs |
| Diagnóstica | "¿Por qué ha pasado?" | Buscar correlaciones |
| **Predictiva** | "¿Qué pasará?" | **Aquí vive tu asignatura** (Minería de Datos / ML) |
| Prescriptiva | "¿Qué debo hacer?" | Automatización, optimización |

**Esto sirve para:** ubicar la minería de datos dentro del mapa general — es el puente entre "entender el pasado" (diagnóstica) y "anticipar el futuro" (predictiva).

### CRISP-DM — el "recetario" de 6 pasos que se repite en TODA la asignatura
**Esto es:** un ciclo de 6 fases para hacer cualquier proyecto de datos de forma ordenada (en vez de improvisar).
**Sirve para:** no perderte ni saltarte pasos importantes.

1. **Entender el negocio** — ¿qué problema quiero resolver?
2. **Entender los datos** — ¿qué tengo? ¿faltan cosas, hay duplicados?
3. **Preparar los datos** — limpiar, rellenar huecos, transformar. **Ojo: esta fase se come el 70-80% del tiempo total.** Altísima probabilidad de examen.
4. **Modelización** — elegir y entrenar el algoritmo.
5. **Evaluación** — ¿el modelo sirve de verdad para el negocio, no solo "en teoría"?
6. **Implementación** — ponerlo a funcionar en producción de verdad.

**Frase resumen que lo explica todo (GIGO):** "Garbage In, Garbage Out" — si metes datos malos, no importa lo bueno que sea tu algoritmo, la respuesta también será mala.

### Cómo se plantea un proyecto de Machine Learning paso a paso (versión larga de CRISP-DM, por si preguntan el detalle)
1. Definir el problema de negocio (¿qué quiero resolver?).
2. Traducirlo al lenguaje de ML (¿cómo puede el ML resolver esto?).
3. Recopilar y entender los datos disponibles.
4. Elegir el "paradigma" adecuado (supervisado, no supervisado...).
5. Preparar los datos (limpiar, transformar).
6. Dividir los datos en entrenamiento / validación / prueba.
7. Elegir el modelo/algoritmo.
8. Entrenar el modelo (ajustar hiperparámetros, validación cruzada).
9. Evaluar el modelo con métricas.
10. Interpretar los resultados.
11. Implementar y desplegar.
12. Monitorizar y mantener (¡el trabajo no acaba al lanzar el modelo!).
13. Documentar y comunicar.

---

# PARTE 1 — Los "paradigmas" de aprendizaje (los 7 "estilos" de aprender de una máquina)

**¿Qué es un "paradigma"?** Piensa en él como un "estilo de enseñanza": la misma máquina puede "aprender" de formas muy distintas según qué tipo de información le dés.

| Paradigma | Esto es... | Se usa para... |
|---|---|---|
| **Supervisado** | Le das ejemplos CON la respuesta correcta (etiquetas), como un profesor corrigiendo deberes | Predecir "sí/no" o un número (churn, precios) |
| **No supervisado** | Le das datos SIN ninguna respuesta correcta, solo para que busque grupos o patrones | Segmentar clientes, encontrar estructuras ocultas |
| **Por refuerzo** | Aprende a base de premios y castigos, probando cosas en un entorno, como entrenar a un perro | Robótica, videojuegos, precios dinámicos |
| **Semi-supervisado** | Mezcla pocos datos etiquetados con muchos datos sin etiquetar | Reconocimiento de voz, análisis de sentimiento |
| **Por transferencia** | Reutiliza lo aprendido en una tarea para otra tarea parecida (no empieza de cero) | Visión artificial, lenguaje natural |
| **De métricas** | Aprende a medir qué tan "parecidas" o "distintas" son dos cosas | Sistemas de recomendación, reconocimiento facial |
| **Activo** | La máquina elige ella misma qué ejemplos quiere que le etiqueten, para aprender más rápido con menos datos | Análisis de imágenes médicas (donde etiquetar es caro) |

### La pregunta mágica para distinguir supervisado de no supervisado
**"¿Tengo una variable objetivo (algo concreto que quiero predecir) en mis datos?"**
- Si SÍ → **Supervisado.** Es como enseñar a alguien a resolver ecuaciones: le das ejercicios CON solución, falla, le corriges, va aprendiendo.
- Si NO → **No supervisado.** Es como darle a alguien una caja de fotos sin etiquetas y pedirle que las agrupe por similitud, sin decirle de antemano "tú eres del grupo A".

**Truco rápido para identificarlo en un examen:** si el caso menciona una variable categórica concreta (normalmente con 2 opciones, tipo sí/no) que quieres predecir → supervisado. Si no hay nada así, solo "quiero encontrar grupos" → no supervisado.

### Casos "mixtos" (muy probable que salga algo así en el examen)
A veces un problema real combina los dos paradigmas, uno detrás del otro:

| Caso | ¿Hay variable objetivo? | Tipo |
|---|---|---|
| Predicción de bajas (churn) | Sí: "se va / no se va" | Supervisado |
| Detección de fraude | Sí: "es fraude / no es fraude" | Supervisado |
| Motor de recomendación (venta cruzada) | Depende: primero hay que descubrir qué productos van juntos | **Mixto**: primero no supervisado (agrupar productos), luego supervisado (recomendar según esa agrupación) |
| Segmentación de clientes para promos | No hay objetivo explícito | No supervisado |

**Idea clave del caso "mixto":** nada impide encadenar los dos enfoques. Primero usas no supervisado para crear una etiqueta que antes no existía, y luego usas esa etiqueta como variable objetivo para un modelo supervisado.

### Aprendizaje supervisado — sus 2 problemas de fondo
1. **Necesita datos etiquetados** — y etiquetar a mano cuesta tiempo y dinero.
2. **Sobreajuste (overfitting)** — el modelo "memoriza" en vez de "aprender", y falla con datos nuevos.
3. **Clases desequilibradas** — ver más abajo en la Parte 5, es importantísimo.

### Aprendizaje por refuerzo — el único que no habíamos tocado todavía
**Esto es:** un "agente" (el programa) prueba acciones en un "entorno" y recibe una "recompensa" (premio) o "castigo" según lo bien o mal que le salga. Con el tiempo, aprende a elegir las acciones que maximizan la recompensa acumulada. Está basado en la psicología conductista (como entrenar a un perro con premios).

**Piezas del puzle:**
- **Agente** → quien decide (ej. un programa que fija precios).
- **Entorno** → el mundo donde actúa (ej. el mercado online).
- **Acción** → lo que puede hacer (ej. subir, bajar o mantener el precio).
- **Recompensa** → el resultado que mide si lo hizo bien (ej. el ingreso neto).
- **Estado** → la situación actual del entorno.

**Ejemplo del documento (precios dinámicos en una tienda online):** unos auriculares cuestan 39€, la competencia los tiene a 37€, y con eso solo convierte el 2,1% de las visitas en ventas. El histórico dice que si bajas a 36€, la conversión sube al 3,5%. El agente prueba bajar el precio a 36€ → las ventas suben y el ingreso mejora → esa decisión se "refuerza" (el agente aprende que bajar el precio en esa situación fue buena idea).

---

# PARTE 2 — Los datos: por qué faltan y qué hacer con ellos

### Tipos de fuentes de datos
- **Estructurados** (tablas, Excel, SQL) → fácil de trabajar, todo en compartimentos fijos.
- **Semi-estructurados** (JSON, XML) → cada registro puede tener campos distintos.
- **No estructurados** (texto, imágenes, audio, vídeo) → sin compartimentos, es el ~80% de los datos de una empresa y el más difícil de procesar.

### ¿Por qué faltan datos? (esto es MUCHO más importante que "cuántos faltan")
| Tipo | En cristiano | Ejemplo | Peligro si lo ignoras |
|---|---|---|---|
| **MCAR** (falta completamente al azar) | Mala suerte pura, no depende de nada | Un sensor falla al azar | Poco riesgo, solo pierdes algo de información |
| **MAR** (falta según OTRA variable que sí tienes) | Falta porque pertenece a un grupo identificable | Los jóvenes no dan su sueldo (depende de la edad, que sí conoces) | Si no lo corriges, sesga resultados; si lo tienes en cuenta, se arregla bien |
| **MNAR** (falta según el propio valor que falta) | Falta justo porque el valor es incómodo de decir | La gente que gana muchísimo no dice cuánto gana | El más peligroso: aunque imputes, el sesgo se queda |

**Truco de examen:** nunca te van a pedir "define MCAR". Te van a poner un caso y preguntar "¿qué le pasa a la media si borras estas filas?" — y la respuesta correcta depende de si eran aleatorias (MCAR, no pasa casi nada) o no (MAR/MNAR, la media se desplaza).

### ¿Qué pasa si borras filas con datos que faltan?
1. **Pierdes potencia estadística** — menos filas, muestra menos fiable.
2. **Sesgas la media** — si lo que falta no era 100% azar, la media se mueve hacia un lado.
3. **Data leakage (fuga de datos)** — si usas estadísticas de TODO el dataset (incluyendo los datos que ibas a usar para examinar el modelo) para rellenar huecos, el modelo "hace trampa": ve información que no debería ver. **Regla de oro: separa primero entrenamiento/validación, e imputa solo con los datos de entrenamiento.**

### Listwise vs. Pairwise (formas de borrar)
- **Listwise:** si a una fila le falta CUALQUIER dato, se borra la fila entera. Simple, pero puedes perder muchísimos datos.
- **Pairwise:** solo ignoras esa fila para el análisis concreto donde falta el dato, pero la conservas para el resto. Guardas más datos, pero cada análisis puede usar un grupo distinto de filas.

### ¿Cuándo elimino una columna (variable) entera?
- Le falta más del 40% de sus valores Y no es crítica para tu pregunta.
- Está muy correlacionada con otra variable que sí está sana (info duplicada).
- El coste de arreglarla es mayor que lo que aporta.

### Imputación (rellenar huecos)
- **Simple** (media/mediana/moda) → rápido, pero "aplana" la variabilidad real de los datos.
- **Predictiva** (k-NN, Random Forest, MICE) → más precisa, pero más cara de calcular.

**Chuleta de cuándo usar qué:**
- Pocos huecos (<5%) y son aleatorios (MCAR) → simplemente borra las filas o usa la media.
- Necesitas rapidez → k-NN.
- Datos críticos (salud, finanzas) → MICE o Random Forest, con validación cuidadosa.
- Streaming/tiempo real → evita métodos pesados e iterativos.

### Normalización — por qué se hace
**Esto es:** poner todas las variables en una escala común (normalmente media 0, desviación ±1).
**Sirve para:** que una variable con números grandes (ej. salario: 18.000-100.000€) no "aplaste" a otra con números pequeños (ej. edad: 0-100) simplemente por tener cifras mayores, sin importar cuál es realmente más relevante. No cambia la forma de los datos, solo la "regla" con la que los mides.

---

# PARTE 3 — Las fórmulas (que sí hay que entender, aunque no memorizar de carrerilla)

El profe insiste: no va a preguntar "escribe la fórmula X de memoria". Pero si te la enseña, es porque espera que sepas **leerla e interpretarla**. Aquí van todas, explicadas.

### Regresión lineal — predecir un número (ej. precio, ventas)
**Esto es:** trazar la mejor línea recta que pasa cerca de tus puntos de datos.
$$y = \omega x + b$$
- y = lo que quieres predecir.
- x = tu variable de entrada.
- ω (omega) y b = los dos números que el algoritmo tiene que "adivinar" (la pendiente y el punto de corte de la recta).

Con varias variables a la vez: $y = b + \omega_0x_0 + \omega_1x_1 + ... + \omega_nx_n$ — en forma matricial simplificada: **y = WX**.

**¿Cómo sabe el algoritmo si su recta es buena?** Con el **MSE (Error Cuadrático Medio)**:
$$MSE = \frac{1}{M}\sum_{i=1}^{M}(y_i - \hat{y}_i)^2$$
**Esto es:** la distancia media entre lo que predijiste (ŷ) y lo que era real (y), elevada al cuadrado para castigar más los errores grandes. **Cuanto más bajo, mejor.**

El algoritmo encuentra los mejores pesos con una fórmula matemática directa (sin tanteo): $\hat{W} = (X^TX)^{-1}X^Ty$ — no necesitas saber derivarla, solo saber que así es como "aprende" sin tener que ir probando.

**¿Cómo saber si el modelo final es bueno?**
- **R² (coeficiente de determinación):** qué % de la variación de tu resultado explican tus variables de entrada. Cerca de 1 = genial.
- **MSE / RMSE:** cuanto más bajo, mejor ajuste.
- **MAE (Error Absoluto Medio):** el promedio de los errores en valor absoluto (sin elevar al cuadrado, así que no castiga tanto los errores enormes).

### Regresión logística — predecir "sí/no" (ej. ¿este cliente se va a ir?)
**Esto es:** como la regresión lineal, pero en vez de dar cualquier número, "aplasta" el resultado con una función llamada **sigmoide** para que siempre salga entre 0 y 1 (una probabilidad).
$$\sigma(X\cdot W + b) = \frac{1}{1+e^{-(X\cdot W+b)}}$$
**Sirve para:** clasificación binaria — fraude/no fraude, churn/no churn, enfermo/sano.

Su función de error se llama **Log-Loss o Entropía Cruzada**:
$$J(w,b) = -\frac{1}{m}\sum_{i=1}^{m}\left[y^{(i)}\log(\hat{y}^{(i)}) + (1-y^{(i)})\log(1-\hat{y}^{(i)})\right]$$
**Esto es:** un castigo que crece muchísimo cuando el modelo está muy seguro de algo y se equivoca (ej. dice "99% seguro de que NO es fraude" y sí lo era). Se minimiza con un método llamado **gradiente descendente** (a diferencia de la lineal, aquí no hay fórmula directa, hay que ir probando poco a poco).

**Limitaciones:** asume que la relación es lineal (en el "logit"), no le gustan las variables muy correlacionadas entre sí (multicolinealidad) y es sensible a valores extremos.

### Naive Bayes — un clasificador basado en probabilidades
**Esto es:** usa el Teorema de Bayes para calcular "dado lo que veo, ¿cuál es la probabilidad de que sea de la clase C?".
$$P(C|F) = \frac{P(F|C)\cdot P(C)}{P(F)}$$
- P(C|F) = lo que quieres saber: probabilidad de la clase, dado lo que observas.
- P(F|C) = si ya supieras la clase, ¿qué probabilidad había de ver estas características?
- P(C) = probabilidad de la clase en general, antes de ver nada.
- P(F) = probabilidad de ver esas características (es una constante, no hace falta calcularla).

Se llama "naive" (ingenuo) porque asume que todas las variables son independientes entre sí — algo que casi nunca es 100% cierto en la realidad, pero **aun así funciona sorprendentemente bien**.

### k-NN (k vecinos más cercanos) — clasificar por parecido
**Esto es:** para clasificar un punto nuevo, mira cuáles son sus "k" vecinos más cercanos (los puntos más parecidos) y le asigna la clase que más se repite entre ellos. No "aprende" de verdad, solo memoriza y compara.

Distancia más usada (Euclídea, para números continuos):
$$d(x,y) = \sqrt{\sum_{i=1}^{n}(y_i - x_i)^2}$$
- Para datos categóricos (sí/no) se usa la **distancia de Hamming**.
- Para evitar penalizar mucho las diferencias grandes, la **distancia Manhattan**.

**Limitación importante (nombre bonito para el examen): "la maldición de la dimensionalidad"** — cuantas más variables (dimensiones) tengas, más se "diluyen" las distancias y peor funciona k-NN. También necesita que normalices los datos antes.

### Árboles de decisión
**Esto es:** una secuencia de preguntas tipo sí/no (ej. "¿lleva menos de 2 meses con nosotros?") hasta llegar a una respuesta final, como un diagrama de flujo.
**Fortaleza:** el más fácil de interpretar de todos — literalmente puedes dibujar el camino de decisiones.
**Limitación:** mucha varianza — un pequeño cambio en los datos de entrada puede generar un árbol completamente distinto.

### SVM (Máquinas de Soporte Vectorial)
**Esto es:** busca la mejor "frontera" (hiperplano) que separa las clases, dejando el máximo margen posible a cada lado.
**Fortaleza:** funciona muy bien con muchísimas variables.
**Limitación:** caro de calcular con datasets grandes, y depende mucho de configurarlo bien (elección del "kernel").

### Ensamblaje de modelos (Random Forest, Gradient Boosting, XGBoost)
**Esto es:** en vez de usar un solo árbol de decisión, combinas MUCHOS árboles y promedias sus resultados (como pedir opinión a un grupo de expertos en vez de a uno solo).
**Fortaleza:** más preciso y más robusto que un solo árbol; reduce el riesgo de sobreajuste.
**Limitación:** más caro de calcular y mucho más difícil de interpretar (se vuelve una "caja negra").
- **Random Forest:** muchos árboles entrenados de forma independiente y aleatoria.
- **Gradient Boosting / XGBoost:** los árboles se construyen uno detrás de otro, cada uno corrigiendo los errores del anterior.

---

# PARTE 4 — ¿Cómo saber si un modelo es bueno? (la parte MÁS importante para el examen, según tus propios apuntes)

### La matriz de confusión — imagina 4 cajones donde caen tus clientes
| | Predicho: se va | Predicho: se queda |
|---|---|---|
| **Real: se va** | ✅ Verdadero Positivo (TP) | ❌ Falso Negativo (FN) |
| **Real: se queda** | ❌ Falso Positivo (FP) | ✅ Verdadero Negativo (VN) |

**Frase que lo resume todo:** los aciertos (✅) no cuestan nada. Los errores (❌) son los que cuestan dinero — y de eso trata casi toda esta parte.

### Las 4 métricas que SIEMPRE salen en examen
$$Accuracy = \frac{TP+TN}{TP+TN+FP+FN} \quad\quad Precision = \frac{TP}{TP+FP}$$
$$Recall = \frac{TP}{TP+FN} \quad\quad\quad F1 = 2\cdot\frac{Precision\cdot Recall}{Precision+Recall}$$

Piensa que tu modelo es un guardia de seguridad decidiendo, cliente por cliente, "se va" o "se queda":
- **Accuracy** — su "nota media": de todos los clientes, ¿a cuántos clasificó bien? **Problema:** si el 99% son de un tipo (ej. 99% no-fraude), un modelo "vago" que siempre diga "no-fraude" ya tiene 99% de accuracy sin servir para nada.
- **Precision** — de todo lo que dijo "esto es fraude", ¿cuánto era realmente fraude? Mide las falsas alarmas.
- **Recall** — de todos los fraudes reales que había, ¿a cuántos consiguió pescar? Es la métrica que más le importa cuando lo que más duele es que se te escape algo (falsos negativos).
- **F1** — el equilibrio entre precision y recall. Es la más fiable cuando las clases están desequilibradas, porque no se deja engañar como el accuracy.

**El trade-off (a más de uno, menos del otro):** si subes el recall (detectas más casos reales), normalmente bajas la precision (más falsas alarmas). La pregunta que decide hacia dónde inclinarte: **¿qué error me hace más daño, el falso negativo o el falso positivo?**

### Curva ROC y AUC
**Esto es:** una gráfica que compara qué tan bien distingue tu modelo entre las dos clases, probando TODOS los umbrales posibles de decisión a la vez.
- **AUC = área bajo esa curva** → la probabilidad de que el modelo ordene correctamente a un positivo por encima de un negativo.
- **0,5** = como tirar una moneda al aire (inaceptable, es puro azar).
- **0,5-0,6** = malo. **0,7-0,8** = aceptable. **0,8-0,9** = bueno. **>0,9** = excelente.
- **⚠️ Si sale 1,0 exacto, sospecha** — igual que con el 100% de accuracy, probablemente hay fuga de datos (data leakage), no un modelo perfecto.

### Desequilibrio de clases (class imbalance) — MUY probable en examen
**Esto es:** cuando una clase es mucho más frecuente que la otra (ej. 90% "no fraude" / 10% "fraude").
**El problema:** el modelo tiende a "apostar siempre por la mayoría" porque estadísticamente le sale a cuenta, y nunca aprende a reconocer bien la clase pequeña (imagina intentar aprender a detectar una enfermedad rara viendo solo 2 pacientes enfermos contra 600 sanos).

**Cómo se arregla:**
- **Undersampling** → quitar datos de la clase mayoritaria (pierdes información).
- **Oversampling / SMOTE** → generar datos sintéticos de la clase minoritaria que imiten sus propiedades estadísticas (introduce algo de "ruido" porque no son datos 100% reales).
- **Ponderación de clases (class weighting)** → decirle al algoritmo que penalice más los errores en la clase pequeña.
- Usar **F1 o recall** en vez de accuracy para evaluar.

### La parte MÁS importante de toda la asignatura: traducir todo a euros
Las métricas (accuracy, F1, AUC...) son matemáticas. Pero al final hay que traducir los errores a dinero real para decidir bien, porque **no todos los errores cuestan lo mismo**.

**Fórmula mental:**
$$Coste\ total \approx (coste\ FN \times n^{\circ} FN) + (coste\ FP \times n^{\circ} FP)$$

**Ejemplo 1 (fraude, del documento) — accuracy más alto ≠ mejor decisión:**
| | Modelo A (~95% accuracy) | Modelo B (~93% accuracy) |
|---|---|---|
| FN (fraude que se escapa) | 40 | 10 |
| FP (cliente bloqueado por error) | 4.995 | 7.000 |
| Coste (FN=500€, FP=5€) | 40×500+4.995×5 = **44.975€** | 10×500+7.000×5 = **40.000€** |

El Modelo B, con PEOR accuracy, ahorra más dinero real, porque comete menos del error caro (FN) aunque comete más del error barato (FP).

**Ejemplo 2 (mismo dataset, ahora comparando AUC en vez de accuracy) — AUC más alto tampoco es garantía:**
| Modelo | Sensibilidad (Recall) | FP rate | AUC | Coste unitario |
|---|---|---|---|---|
| A | 0,94 | 0,25 | 0,85 | 10×(1−0,94)+1×0,25 = **0,85** |
| B | 0,88 | 0,15 | **0,90** | 10×(1−0,88)+1×0,15 = **1,35** |

Aquí el Modelo A tiene PEOR AUC (0,85 vs 0,90) pero MENOR coste (0,85 vs 1,35), porque detecta más casos reales (mayor sensibilidad/recall) y en este negocio un falso negativo cuesta 10 veces más que un falso positivo. **Moraleja que se repite en TODO el temario: el ganador se decide con el coste real de negocio, nunca solo con la métrica matemática.**

Y un matiz importante: ese ahorro es una reducción de **coste analítico**, no el ROI final — al ROI real hay que restarle lo que cuesta poner el modelo en producción (servidor, mantenimiento...). Y antes de comparar modelos entre sí, el primer filtro siempre es comparar tu mejor modelo contra el sistema actual (aunque sea un proceso manual); si no lo mejora, no aporta valor y ahí se acaba la conversación.

### La señal de alarma que se repite una y otra vez en tus apuntes
**Si un modelo te da 100% de accuracy, o un AUC de 1,0 exacto, DESCONFÍA.** Con estadística real, la perfección no existe. Casi siempre es un error de configuración o **fuga de datos (data leakage)**: el modelo ya "vio" antes, de alguna forma, los datos con los que le estás examinando (ejemplo real que contó el profesor: un modelo entrenado con tuits, evaluado luego con tuits que ya estaban en su propio entrenamiento → clasificaba "perfecto" porque se los sabía de memoria, no porque hubiera aprendido a generalizar).

---

# PARTE 5 — Aprendizaje NO supervisado: buscar grupos sin que nadie te diga cuáles son

**Recordatorio del concepto:** aquí no hay variable objetivo ni etiquetas — el algoritmo busca patrones o afinidades por sí mismo, comparando los datos entre ellos.

### Las 2 distancias que hay que entender siempre
- **Distancia intra-cluster** (dentro del mismo grupo) → queremos que sea **pequeña** (el grupo va compacto).
- **Distancia inter-cluster** (entre grupos distintos) → queremos que sea **grande** (los grupos están bien diferenciados).

### Algoritmos de clustering (agrupar)
| Algoritmo | Esto es... | Ventaja | Pero... |
|---|---|---|---|
| **k-Means** | Reparte los datos en "k" grupos, tú decides cuántos grupos (k) de antemano | Rápido y sencillo | Hay que adivinar cuántos grupos hay; asume que son "redonditos" (esféricos) |
| **DBSCAN** | Agrupa puntos que están muy juntos (densos); los puntos sueltos los marca como "ruido/outlier" | No necesitas decir cuántos grupos hay; detecta formas raras y outliers solo | Depende mucho de ajustar bien 2 parámetros: ε (epsilon, distancia de vecindad) y MinPts (mínimo de puntos para formar un grupo) |
| **Jerárquico (aglomerativo)** | Empieza con cada punto como su propio grupo y va fusionando los más cercanos, dejando un "árbol" (dendrograma) de cómo se fueron uniendo | No necesitas fijar "k" de antemano — cortas el árbol donde quieras después | Caro de calcular con muchos datos |

### El coeficiente de silueta — ¿mis grupos son buenos?
$$s = \frac{b-a}{\max(a,b)}$$
- a = qué tan lejos está un punto, en promedio, de los de SU MISMO grupo.
- b = qué tan lejos está del grupo vecino más cercano.
- **Cerca de 1** → separación estupenda. **Entre 0 y 0,5** → aceptable, pero revisa cuántos grupos (k) pediste. **Menor que 0** → ese punto probablemente está mal colocado.

**Cuándo la silueta puede fallarte:**
- Con muchas variables (alta dimensionalidad), todas las distancias empiezan a parecerse → la métrica pierde fiabilidad.
- Grupos muy desequilibrados en tamaño → un grupo enorme puede "esconder" una minoría importante.
- Ruido y outliers → distorsionan el centro del grupo.
- **Siempre hay que validar con el negocio:** la matemática puede decir que un número de grupos es "estadísticamente perfecto", pero si esos grupos tienen sentido real para la empresa (ej. "jóvenes sin cargas familiares") lo decide el equipo de negocio, no el algoritmo.

### Reducción de dimensionalidad — "aplanar" datos con muchas variables para poder verlos
| Técnica | Esto es... | Se usa para... |
|---|---|---|
| **PCA** | Encuentra las direcciones donde los datos varían más y te quedas solo con esas, descartando el resto | Reducir variables perdiendo la mínima información posible, de forma rápida y lineal |
| **t-SNE** | Prioriza que los puntos que estaban cerca sigan cerca al aplanar a 2D | Sobre todo para VISUALIZAR, no tanto para preprocesar; lento con datasets grandes |
| **UMAP** | Como t-SNE, pero más rápido y conserva mejor tanto la estructura "de barrio" (local) como la "de ciudad" (global) | Datasets grandes donde t-SNE tardaría demasiado |

Pasos del algoritmo de PCA (por si preguntan el proceso, no la fórmula): 1) Estandarizar las variables. 2) Calcular cómo varían juntas (matriz de covarianza). 3) Sacar las "direcciones" de máxima varianza (componentes principales). 4) Quedarte solo con las que explican la mayoría de la variación (ej. 80%). 5) Proyectar los datos con menos dimensiones.

### GMM (Modelos de Mezcla Gaussianos)
**Esto es:** en vez de asignar cada punto a un grupo de forma "dura" (como k-Means), le da a cada punto una PROBABILIDAD de pertenecer a cada grupo.
**Sirve para:** cuando los grupos se solapan o tienen forma elíptica, y cuando necesitas saber "cuánto" pertenece algo a un grupo, no solo "sí o no". Aplicaciones: segmentación de clientes, detección de anomalías, reconocimiento de voz.

### Detección de anomalías — encontrar "lo raro" sin que nadie te diga qué es raro
**Esto es:** buscar puntos que se comportan de forma distinta al resto del grupo (posibles errores, fraudes, fallos).

**Isolation Forest** — cómo funciona:
1. Divide el dataset al azar (una variable y un punto de corte cada vez) hasta que cada punto queda aislado.
2. Construye muchos árboles aleatorios así (un "bosque").
3. Los puntos que se aíslan con MUY POCAS divisiones son sospechosos de ser anomalías (una anomalía es "rara y distinta", así que es fácil separarla del resto en pocos pasos).
4. Puntuación cercana a 1 = anomalía; cercana a 0,5 = punto normal.
**Ventaja:** no necesita normalizar los datos y es rápido incluso con muchísimos datos (bueno para tiempo real).

**Autoencoders (red neuronal) para detectar anomalías:**
- Tiene 3 partes: un "codificador" que comprime los datos, una capa intermedia con esa versión reducida, y un "decodificador" que intenta reconstruir el dato original.
- Se entrena SOLO con datos normales, aprendiendo a reconstruirlos bien.
- Cuando le metes un dato nuevo que no consigue reconstruir bien (mucho "error de reconstrucción"), probablemente es una anomalía — ese error actúa como la puntuación de rareza.
- Aplicaciones: detectar fallos en maquinaria, fraude, mantenimiento predictivo.

### Síntesis final — ¿qué algoritmo no supervisado elijo? (resumen que aparece literalmente en tus apuntes)
- **k-Means** → grupos compactos y "redondos", cuando ya sabes (o puedes estimar) cuántos grupos hay. Rápido y sencillo.
- **DBSCAN** → grupos de forma irregular y detecta outliers solo, sin que le digas cuántos grupos hay.
- **Jerárquico** → cuando quieres explorar la estructura a distintos niveles de detalle (el dendrograma como mapa).
- **PCA** → reducir dimensiones conservando la máxima varianza; limpieza/preprocesamiento.
- **t-SNE / UMAP** → visualizar datos complejos en 2D/3D; UMAP es más rápido y preserva mejor la estructura global.
- **GMM** → grupos que se solapan o son elípticos, cuando necesitas probabilidades en vez de un "sí o no" tajante.
- **Isolation Forest / Autoencoders** → detección de anomalías; el primero para eficiencia con muchísimos datos, el segundo para datos más complejos y de muchas dimensiones.

---

# PARTE 6 — La herramienta: Orange Data Mining (a nivel de concepto, no de clics)

No hace falta memorizar la secuencia exacta de clics, pero sí saber "qué widget necesito para lograr X":

| Widget | Para qué sirve |
|---|---|
| **File** | Cargar los datos |
| **Feature Statistics** | Ver estadísticas descriptivas (media, mediana, cuántos faltan...) |
| **Data Table** | Ver los datos en crudo, fila por fila |
| **Distributions / Scatter Plot / Violin Plot** | Visualizar los datos para explorarlos |
| **Select Columns / Select Rows** | Filtrar variables o filas concretas |
| **Data Sampler** | Dividir en entrenamiento/validación (80/20 es lo típico) |
| **Preprocess** | Limpiar, imputar o normalizar antes de modelar |
| **Test and Score** | Entrenar y comparar varios modelos a la vez |
| **Confusion Matrix / ROC Analysis / Calibration Plot** | Evaluar qué tan bien predicen los modelos |
| **k-Means / DBSCAN / Distances + Hierarchical Clustering** | Clustering |
| **PCA / t-SNE / UMAP** | Reducir dimensiones para poder visualizar los grupos en 2D |

---

# PARTE 7 — La chuleta final: "¿qué pasa si...?"

- **¿Qué pasa si elimino filas con datos faltantes sin mirar por qué faltaban?** → Riesgo de sesgar la media (si no eran aleatorias, MCAR) y perder potencia estadística.
- **¿Qué pasa si imputo usando estadísticas de TODO el dataset (train+test)?** → Fuga de datos (data leakage): el modelo ve información que no debería ver.
- **¿Qué pasa si elijo el modelo solo mirando el accuracy?** → Puede ser peor decisión de negocio si el error barato y el caro no cuestan lo mismo.
- **¿Qué pasa si subo el recall?** → Normalmente bajo la precision — es un trade-off, no una mejora gratis.
- **¿Qué pasa si mis clases están desequilibradas y confío solo en el accuracy?** → Un modelo "vago" que siempre predice la clase mayoritaria puede tener accuracy altísimo sin servir para nada; toca usar F1 o recall.
- **¿Qué pasa si un modelo me da 100% de accuracy o AUC = 1,0?** → Sospecha: la perfección estadística no existe en la vida real, casi seguro hay fuga de datos.
- **¿Qué pasa si uso k-Means sin saber cuántos clusters hay de verdad?** → Tienes que fijar "k" a mano; la silueta te avisa si te equivocaste, pero hay que validar con negocio igualmente.
- **¿Qué fase de CRISP-DM consume más tiempo?** → Preparación de datos (70-80%).
- **¿Cuándo NO deberías usar Machine Learning aunque puedas?** → Si no es ético, si una solución simple ya funciona igual, si un solo fallo puede ser catastrófico, o si no es rentable.
- **¿Cómo distingo supervisado de no supervisado en un caso de negocio?** → Preguntándote si hay una variable objetivo clara que quieras predecir.

---

# Cómo repasar esto en el tiempo que te queda
1. Repasa cada tabla de "esto es / sirve para / pero..." y pregúntate: si el profesor cambia el ejemplo (otro sector, otro dataset), ¿sigo sabiendo razonar la respuesta?
2. Para cada algoritmo, quédate con **una frase de idea central + una ventaja + una limitación** — es lo que más se pregunta a nivel de teoría general, más que la fórmula exacta.
3. Repasa los DOS ejemplos numéricos de coste (fraude con accuracy, y el de sensibilidad/AUC) hasta que puedas explicarlos sin mirar — son los ejemplos "ancla" que conectan casi todo el temario de evaluación.
4. Si te preguntan por Orange, piensa en "qué widget necesito para lograr X", no en la secuencia exacta de clics.
5. Repasa la lista de los 7 paradigmas de aprendizaje al menos hasta poder decir de cada uno: qué es, y un ejemplo de uso.
