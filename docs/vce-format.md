# Especificación del formato .vce (Avanset VCE Simulator Pro)

**Versión de documento**: 0.1 (borrador inicial, FASE 1)
**Fecha**: 2026-11-30
**Método**: Análisis clean-room sobre dos archivos `.vce` proporcionados por el usuario
  - `Microsoft.examanswers.AZ-900.v2026-10-02.by.harvey.179q.vce` (1,357,911 bytes, 179 preguntas)
  - `Microsoft.test-king.MS-700.v2026-10-21.by.xavier.139q.vce`   (1,957,012 bytes, 139 preguntas)

## Aviso legal / clean-room

Esta especificación se derivó **únicamente** observando los bytes de los archivos `.vce`
que el usuario posee legalmente. No se utilizó código fuente, binarios ni documentación
interna de Avanset. Cualquier implementación derivada de este documento es una obra
independiente y se distribuye bajo la licencia del proyecto Open-Exam-Suite (GPL-3.0).

El objetivo es **interoperabilidad** con archivos `.vce` ya descargados. No se documenta
ni se persigue evasión de DRM, licencias ni verificación de software.

---

## 1. Visión general

Un archivo `.vce` está compuesto por:

```
+------------------+  offset 0
|     Header       |  13 bytes fijos + N bytes de clave/IV
+------------------+
|                  |
|   Cuerpo         |  Secuencia de registros TLV anidados
|   (records)      |
|                  |
+------------------+  EOF
```

El cuerpo está formado por **registros** delimitados por marcadores binarios
(apertura + cierre). El contenido entre marcadores está **cifrado o comprimido**
(entropy ~8.0/8.0). Los marcadores themselves no están cifrados.

---

## 2. Header

### 2.1 Layout confirmado

| Offset | Tamaño | Valor observado | Interpretación |
|--------|--------|------------------|----------------|
| 0x00   | 4      | `85 a8 06 02`    | Magic signature (constante en ambos archivos) |
| 0x04   | 4      | `04 00 00 00`    | Versión de formato = 4 (LE uint32) |
| 0x08   | 1      | varía            | Sub-versión o contador corto (0xea en AZ-900, 0xbd en MS-700) |
| 0x09   | 4      | `00 05 02 07`    | Sub-header constante (¿primer marcador interno?) |
| 0x0D   | ~51+   | alto-entropía    | Bloque de clave/IV/material de cifrado |

El primer marcador `XX 01 02 07` aparece alrededor del offset **0x0D14** (3.312 bytes
después del sub-header). El espacio entre `0x0D` y `0x0D14` contiene datos de entropía
moderada (~5.5 bits/byte), lo que sugiere una mezcla de números pequeños + bytes
pseudo-aleatorios — consistente con **tabla de claves/IVs** o **material KDF**.

### 2.2 Magic bytes

```
85 A8 06 02 04 00 00 00 ?? 00 05 02 07
```

Los primeros 8 bytes son idénticos en ambos archivos y constituyen la firma
del formato VCE v4. Los 5 bytes siguientes son constantes excepto por el byte
individual en offset 8.

---

## 3. Marcadores de registro

### 3.1 Marcador de apertura (4 bytes)

```
[TAG:1] [01] [02] [07]
```

- `TAG` ∈ {0x15, 0x25, 0x35, 0x45, 0x55, 0x65, 0x75, 0x85, 0x95, 0xA5, 0xB5, 0xC5, 0xD5}
- Patrón: `TAG = (N << 4) | 0x05`, donde N parece ser el tipo de registro.
- Los 3 bytes `01 02 07` son **literales constantes** en toda apertura.

### 3.2 Marcador de cierre (3 bytes)

```
[TAG:1] [02] [07]
```

- Cierre principal: `01 02 07` — empareja 1:1 con las aperturas (confirmado:
  aperturas = cerraduras `01 02 07` exactamente).
- Cierres internos: `YY 02 07` con YY ∈ {0x04, 0x05, 0x06, 0x07, 0x08, 0x09,
  0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F} — separadores de sub-campos dentro de un registro.

### 3.3 Interpretación

Cada registro sigue el patrón:

```
[opening: TAG 01 02 07]
  [payload bytes...]
  [optional sub-closings: YY 02 07 ...]
[closing: 01 02 07]
```

El byte TAG del cierre es siempre 0x01. Los sub-cierres internos (YY != 0x01)
actúan como separadores de sub-estructuras dentro del payload.

---

## 4. Tipos de registro observados

| TAG   | Tamaño típico | # en AZ-900 (179q) | # en MS-700 (139q) | Hipótesis |
|-------|---------------|--------------------|--------------------|-----------|
| 0x15  | 33 bytes      | 182                | 149                | Opción de respuesta corta / metadata de pregunta |
| 0x25  | 47 bytes      | 159                | 126                | Sección / opción larga |
| 0x35  | 57 KB         | 1                  | 5                  | Blob grande (¿imagen embebida o bloque de questions?) |
| 0x45  | 78 bytes      | 4                  | 2                  | Metadata rara |
| 0x55  | 90 / 103 / variable | 197          | **139 (=qcount)**  | **REGISTRO QUESTION** (alta confianza) |
| 0x65  | 138           | 0                  | 1                  | Pregunta con contenido largo |
| 0x75  | 122           | 3                  | 2                  | Pregunta con contenido medio |
| 0x95  | 154           | 1                  | 8                  | Pregunta con explicación larga |
| 0xA5  | 170           | 1                  | 2                  | Pregunta con explicación muy larga |
| 0xB5  | 186           | 1                  | 1                  | — |
| 0xD5  | 222-226       | 1                  | 1                  | ¿Encabezado de sección o registro de fin? |

Observación clave: en MS-700, el número de registros `0x55` coincide **exactamente**
con el número de preguntas (139). En AZ-900 hay 18 registros extra de tipo 0x55,
que podrían corresponder a 18 secciones (cabeceras) además de las 179 preguntas.

Los tamaños grandes de `0x55` (1.841, 2.577, 2.769 bytes) probablemente corresponden
a preguntas con imágenes embebidas o texto extenso.

---

## 5. Estructura interna de un registro

### 5.1 Registro 0x15 (33 bytes) — confirmado por análisis de posición

```
Offset  Tamaño  Contenido
0       4       Marcador `15 01 02 07`
4       5       `XX XX XX 00 00` (posible longitud 24-bit + 2 nulos)
9       16      Payload (alto-entropía, posiblemente cifrado)
25      1       Pequeño entero (0..5) — ¿tipo/contador?
26      3       `00 00 00` (padding)
29      3       `01 00 00` (constante, ¿flag booleano? ¿always-1?)
32      1       Byte variable (¿checksum?)
```

### 5.2 Registro 0x25 (47 bytes)

```
Offset  Tamaño  Contenido
0       4       Marcador `25 01 02 07`
4       5       `XX XX XX 00 00`
9       33      Payload (alto-entropía)
42      3       Bytes bajos variables
44      1       Pequeño entero (0, 2, 3)
45      2       `02 07` (inicio del siguiente marcador de cierre)
```

### 5.3 Registro 0x55 (90 o 103 bytes) — QUESTION

Variante de 103 bytes (vista 24 veces en AZ-900, 15 en MS-700):

```
Offset  Tamaño  Contenido
0       4       Marcador `55 01 02 07`
4       5       `XX XX XX 00 00` (longitud 24-bit LE?)
9       80      Payload (cifrado)
89      1       Pequeño entero (0x09 dominante en MS-700)
90      4       `FF FF FF FF` en MS-700, o entero pequeño en AZ-900
94      8       `05 00 00 00 00 00 00 00` (uint64 = 5, constante)
102     1       Byte variable
```

La presencia de `FF FF FF FF` (uint32 = -1) seguida de `05 00 00 00 00 00 00 00`
(uint64 = 5) en MS-700 es muy consistente y probablemente sea un campo
"question_type" + "option_count".

---

## 6. Cifrado de payloads

### 6.1 Confirmado

- Entropía global: 7.9979 (AZ-900) / 7.9994 (MS-700) bits/byte ≈ aleatorio uniforme.
- Los marcadores (apertura/cierre) **no** están cifrados; son constantes predecibles.
- XOR simple con cualquier marca de 4 bytes **no** produce texto ASCII legible.
- No se detectaron cabeceras zlib (`78 01`, `78 9C`, `78 DA`) válidas — las
  apariciones son falsos positivos en datos aleatorios.

### 6.2 Hipótesis (no confirmada)

- Cifrado simétrico con clave derivada del header (offset 0x0D-0x3F).
- Posible AES-128-CBC con IV + KEY en los primeros 32 bytes del bloque de claves.
- El byte variable en offset 0x08 podría ser un selector de clave o versión.

### 6.3 Implicación

Para implementar el parser **completo** (no solo el framing) será necesario
determinar el algoritmo de descifrado. Esto requiere **dinámica** del binario
VCE Simulator (análisis con REA + Ghidra/x64dbg) o más archivos `.vce` para
estadística comparativa.

El parser de framing descrito aquí se puede implementar y ya es útil: permite
**enumerar los registros** de un archivo `.vce` sin descifrarlos, lo que sirve
para auditoría, validación de integridad y como base para futura labor de
descifrado.

---

## 7. Resumen de lo implementable ahora

| Componente | Implementable | Notas |
|------------|---------------|-------|
| Detección de magic bytes | Sí | `85 A8 06 02 04 00 00 00` |
| Parseo de versión | Sí | LE uint32 en offset 4 |
| Enumeración de registros | Sí | Scan de `XX 01 02 07` y emparejado con `01 02 07` |
| Identificación de tipo | Sí | Tag byte → tabla de tipos |
| Validación de cierre | Sí | Cada apertura tiene un cierre `01 02 07` |
| Conteo de preguntas | Sí | # registros con tag 0x55 |
| Lectura de payloads | No | Requieren descifrado (pendiente) |
| Render de preguntas | No | Requiere descifrado + mapeo a modelo Exam |

---

## 8. Próximos pasos recomendados

1. **Validar con más archivos**: cuantos más `.vce` analicemos, más seguro el
   mapping tag→tipo.
2. **Análisis dinámico del binario VCE Simulator** con REA + x64dbg para
   identificar:
   - La rutina de descifrado (punto de entrada del parser)
   - La función de derivación de clave (si la clave no está en el archivo)
   - El algoritmo exacto (AES, RC4, custom?)
3. **Implementar el parser de framing** en C# dentro de Open-Exam-Suite
   (clase `VceReader`) que:
   - Detecte magic bytes
   - Enumere registros sin descifrar payloads
   - Lance `ExamReadResult` con `IsLegacy=true` y un examen "vacío" que liste
     los registros encontrados (sin texto descifrado)
4. **Cuando se descifre el payload**: mapear bytes descifrados al modelo `Exam`
   de Open-Exam-Suite (Properties / Section / Question / Option).

---

## 9. Limitaciones de este análisis

- Solo se analizaron **2 archivos**. Las hipótesis sobre significado de tags
  son inferencias estadísticas, no certezas absolutas.
- No se ha verificado la presencia de **imágenes embebidas** (los registros
  grandes de 0x55 podrían contenerlas, pero no se ha confirmado).
- El **algoritmo de cifrado** es especulación basada en evidencia indirecta.
- No se ha verificado si los archivos están **completamente** cifrados o si
  algunos registros (como Properties del examen) están en claro.
