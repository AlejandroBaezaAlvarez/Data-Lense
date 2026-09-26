import pathlib, re
base = pathlib.Path(r"C:\Users\Alejandro\Data Lense")

p = base/'Assets/Scripts/DataProcessor.cs'
t = p.read_text(encoding='utf-8')
fixes = [
    ('genera datos sint','generates synthetic data for the minority class'),
    ('calcula pesos para penalizar la clase peque','calculates weights to penalize the small class'),
    ('media o mediana seg','mean or median according to skew/outliers'),
    ('borra las filas con nulo en esta columna (listwise), ignorando el umbral autom','deletes rows with null in this column (listwise), ignoring the automatic threshold'),
    ('Split train/validation + par','Split train/validation + imputation parameters (no leakage)'),
    ('AN','INITIAL ANALYSIS (EDA)'),
]
# Simpler: just replace any line containing those garbled markers with English
# Do brute force replacements for � patterns
t = t.replace('sint\uFFFDticos', 'synthetic')
t = t.replace('peque\uFFFD', 'small')
t = t.replace('seg\uFFFDn', 'according to')
t = t.replace('autom\uFFFD', 'automatic')
t = t.replace('par\uFFFDmetros', 'parameters')
t = t.replace('imputaci\uFFFDn', 'imputation')
t = t.replace('AN\uFFFD', 'AN')
t = t.replace('DETECCI\uFFFDN', 'DETECTION')
t = t.replace('CLASIFICACI\uFFFDN', 'CLASSIFICATION')
t = t.replace('\uFFFDndice', 'index')
t = t.replace('c\uFFFDdigo', 'codigo')
# Now translate comment headers to English where still Spanish
t = t.replace('// 1. AN', '// 1. INITIAL ANALYSIS')
t = t.replace('// 4. DETECTION DE OUTLIERS', '// 4. OUTLIER DETECTION')
t = t.replace('// 4. DETECCI', '// 4. OUTLIER DETECTION')
t = t.replace('// 2. CLASIFICACI', '// 2. MCAR / MAR / MNAR CLASSIFICATION')
t = t.replace('// 2. CLASSIFICATION MCAR', '// 2. MCAR / MAR / MNAR CLASSIFICATION')
# Clean leftover �
t = t.replace('\uFFFD', '')
# Ensure headers are correct English
t = t.replace('// 1. INITIAL ANALYSIS (EDA)', '// 1. INITIAL ANALYSIS (EDA)')
t = t.replace('// Helper para mapear el indice', '// Helper to map the index')
p.write_text(t, encoding='utf-8')
print('DP accent fixed')

p = base/'Assets/Scripts/MenuManager.cs'
t = p.read_text(encoding='utf-8')
t = t.replace('Datos borrados. De vuelta al men', 'Data cleared. Returning to main menu.')
t = t.replace('men\uFFFD', 'menu')
t = t.replace('imputaci\uFFFDn', 'imputation')
t = t.replace('M\uFFFDto', 'Method')
t = t.replace('m\uFFFtdo', 'method')
t = t.replace('M\uFFFD', 'M')
t = t.replace('ajustar\uFFFD', 'adjust')
t = t.replace('despu\uFFFD', 'afterwards')
t = t.replace('n\uFFFDmero', 'number')
# Now translate comments
t = t.replace('// Popup "Tipo de imputation"', '// "Imputation type" popup')
t = t.replace('// Popup "Method"', '// "Method" popup')
t = t.replace('// este method ya ajusta la altura internamente', '// this method already adjusts height internally')
t = t.replace('// ---------------------- M', '// ---------------------- UI HELPER METHODS ')
t = t.replace('// altura inicial, se ajustar', '// initial height, will be adjusted afterwards')
t = t.replace('// Ajusta la altura del popup', '// Adjust popup height')
# Full Spanish headers already translated earlier, ensure correct
t = t.replace('\uFFFD', '')
p.write_text(t, encoding='utf-8')
print('MM accent fixed')

pat = re.compile(r'[áéíóúñÁÉÍÓÚÑ¿¡]')
for q in [base/'Assets/Scripts/DataProcessor.cs', base/'Assets/Scripts/MenuManager.cs']:
    txt=q.read_text(encoding='utf-8')
    hits=[l for l in txt.splitlines() if pat.search(l)]
    print(q.name, len(hits))
    for h in hits[:5]:
        print(h[:140])
