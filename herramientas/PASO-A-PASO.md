# Paso a paso: qué hace cada script y en qué orden se corre

Todos los scripts se ejecutan desde **Windows PowerShell**, en la carpeta del repositorio, con este formato:

```powershell
cd C:\Users\Pola\Documents\Repo\AcademIA          # o donde esté el repositorio (C:\AcademIA-repo en otra PC)
powershell -ExecutionPolicy Bypass -File herramientas\<carpeta>\<script>.ps1 [opciones]
```

Ninguno necesita administrador. Todos se pueden repetir sin problema: lo que ya está hecho se saltea. Las
credenciales de las bases y de los usuarios del sitio están en `herramientas\credenciales-sitio-local.txt`, que está
excluido de git.

---

## 1. Qué queda funcionando

| Componente | Dirección | Lo levanta |
|---|---|---|
| Sitio de UCSE (copia local) y su botón **AcademIA** en el menú de secciones | http://localhost/investigacion/web/index.php → menú "AcademIA" | `iniciar-sitio-local.ps1` |
| Base del sitio (MariaDB) | 127.0.0.1:3307 | `iniciar-sitio-local.ps1` |
| Índice de AcademIA (PostgreSQL + pgvector) | 127.0.0.1:5432 | `iniciar-bases.ps1` |
| Modelo de lenguaje local (llama.cpp + Qwen3-4B) | http://127.0.0.1:8081 | `iniciar-modelo-local.ps1` |
| API de AcademIA (búsqueda y chat) | http://localhost:5080/api/estado | `C:\AcademIA\api\Academia.Api.exe` |
| Ingestor en vigilancia (detecta informes nuevos en el sitio) | — | `C:\AcademIA\ingestor\Academia.Ingestor.exe --vigilar` |

**La tarea programada "AcademIA" levanta todo esto sola al iniciar sesión en Windows**, en el orden correcto. Los
pasos manuales de abajo son para la primera instalación, o para levantar algo suelto.

---

## 2. Instalación (una sola vez)

### Opción recomendada: todo junto

```powershell
powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -SitioLocal
```

Ejecuta, en este orden, los pasos de la opción manual, publica la API y el ingestor, aplica el esquema, registra la
tarea "AcademIA" y la inicia. Tarda de 10 a 20 minutos si los modelos ya están descargados, y más si tiene que bajarlos
(4,6 GB). Si la base de AcademIA está vacía, la primera indexación tarda unas 2 horas; con `-CacheEmbeddings` (ver
`docs\INSTALACION-PC-NUEVA.md`), minutos.

Opciones útiles:

| Opción | Para qué |
|---|---|
| `-SitioLocal` | Instala la copia del sitio de UCSE, con el botón AcademIA en el menú de secciones, y conecta todo. **Es la que se usa ahora** |
| `-SinVerificar` | No corre la verificación del modelo (ahorra ~30 s al reinstalar) |
| `-SinModeloLocal` | Sin modelo local (para usar Claude en la nube) |
| `-Aceleracion auto` (por defecto), `gpu` o `cpu` | `auto`: si hay placa NVIDIA instala la versión CUDA y Qwen3-8B, y al iniciar usa la placa (si falla, la CPU). `gpu`: los instala aunque esta PC no tenga placa, para armar el kit de otra. `cpu`: nunca usa la placa |
| `-CacheEmbeddings <archivo>` y `-Publicacion <carpeta>` | Instalar desde el kit (`preparar-kit.ps1`) |

### Opción manual: script por script

Sirve para entender qué hace cada paso, o para rehacer solo uno.

| Orden | Script | Qué hace | Tiempo |
|---:|---|---|---|
| 1 | `entorno-dev\instalar-entorno-dev.ps1` | Instala PostgreSQL 16 + pgvector y MariaDB en `C:\AcademIA`, genera las claves y crea las variables de entorno | 5 a 10 min |
| 2 | `entorno-dev\descargar-modelo.ps1` | Baja y verifica el modelo de búsqueda BGE-M3 (2,2 GB) | ~25 min la primera vez |
| 3 | `entorno-dev\instalar-modelo-local.ps1` | Baja y verifica llama.cpp y el modelo de lenguaje Qwen3-4B (2,4 GB). Si hay placa NVIDIA, también la versión CUDA y Qwen3-8B (5,6 GB más) | ~20 min la primera vez (~45 con placa) |
| 4 | `sitio-local\instalar-sitio-local.ps1` | Hace lo siguiente y deja el sitio corriendo | 2 a 3 min |
| 5 | `demo\instalar-demo.ps1 -SitioLocal` | Publica el ingestor y la API, los conecta al sitio, aplica el esquema y registra la tarea (repite 1 a 4, que se saltean) | 3 a 5 min |

Qué hace `instalar-sitio-local.ps1` (paso 4):
- instala PHP 7.0 portable;
- copia el sitio a `C:\AcademIA\sitio\www\investigacion`, sin tocar `Proyecto UCSE`;
- agrega el botón AcademIA en el menú de secciones de `web` (portada e Investigaciones) y la página `web/academia.php`;
- crea la base del sitio en el puerto 3307 y le carga la copia de la base;
- crea el usuario de solo lectura para AcademIA.

---

## 3. Iniciar (cada vez que se prende la PC)

**Automático:** iniciar sesión en Windows y esperar 1 o 2 minutos. La tarea "AcademIA" corre
`C:\AcademIA\scripts\iniciar-academia.ps1`, que hace los pasos de abajo en orden.

**Sin reiniciar:**

```powershell
Start-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA'
```

**A mano, componente por componente** (en este orden; cada paso necesita el anterior):

```powershell
# 1. Índice de AcademIA (PostgreSQL). -SinMariaDb: con el sitio local no hace falta la MariaDB propia (3306).
powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\iniciar-bases.ps1 -SinMariaDb
# 2. Sitio de UCSE y su base (3307). El ingestor lee esa base.
powershell -ExecutionPolicy Bypass -File herramientas\sitio-local\iniciar-sitio-local.ps1
# 3. Modelo de lenguaje local (tarda unos 10 s en cargar). Usa la placa NVIDIA si hay una usable; si no, la CPU.
#    Para forzar la CPU: agregar -Aceleracion cpu. Lo que quedo andando: C:\AcademIA\llm\modelo-activo.json
powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\iniciar-modelo-local.ps1
# 4. API de AcademIA (se deja corriendo; en otra ventana).
Start-Process C:\AcademIA\api\Academia.Api.exe -WorkingDirectory C:\AcademIA\api -WindowStyle Hidden
# 5. Ingestor en vigilancia (se deja corriendo; consulta el sitio cada 2 minutos).
Start-Process C:\AcademIA\ingestor\Academia.Ingestor.exe -ArgumentList '--vigilar' -WorkingDirectory C:\AcademIA\ingestor -WindowStyle Hidden
```

Para que los pasos 4 y 5 tomen las variables de entorno, abrí PowerShell **después** de la instalación.

---

## 4. Comprobar que está todo arriba

```powershell
Invoke-RestMethod http://localhost:5080/api/estado        # modeloCargado: True, informesIndexados: 73, chat: local
C:\AcademIA\ingestor\reporte-ingesta.bat                  # estado del índice y últimas corridas
Get-Process php, mariadbd, postgres, llama-server, Academia.Api, Academia.Ingestor | Select Name, Id
```

Y en el navegador:
- **Sitio:** http://localhost/investigacion/web/index.php → menú **AcademIA** (al lado de Investigaciones) → se abre el chat en otra pestaña.
- **Administración del sitio:** http://localhost/investigacion/admin/iniciar.php (usuarios en
  `credenciales-sitio-local.txt`).

---

## 5. Detener

```powershell
powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\detener-academia.ps1               # todo: tarea, ingestor, API, modelo, sitio y bases
powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\detener-academia.ps1 -DejarBases   # deja las bases y el sitio
powershell -ExecutionPolicy Bypass -File herramientas\sitio-local\detener-sitio-local.ps1      # solo el sitio y su base
powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\detener-bases.ps1            # solo PostgreSQL y la MariaDB propia
```

---

## 6. Otros scripts

| Script | Para qué | Cuándo |
|---|---|---|
| `pruebas\probar-chat.ps1` | Hace 10 consultas al chat y guarda un reporte en `C:\AcademIA\datos\reportes` | Para evaluar el chat o comparar el modelo local con la nube |
| `pruebas\medir-modelo-local.ps1` | Mide al modelo que está corriendo con un pedido del tamaño de una respuesta típica (lectura y escritura en tokens/s) y estima el tiempo por respuesta | Para comparar CPU y placa de video, o Qwen3-4B y Qwen3-8B |
| `demo\preparar-kit.ps1 -Destino E:\kit` | Arma un kit para instalar en otra PC sin .NET ni descargas grandes. Lleva lo de la placa NVIDIA si está en esta PC; `-SinGpu` lo deja afuera | Antes de instalar en la PC de la demo |
| `demo\desinstalar-demo.ps1 [-BorrarTodo]` | Detiene todo y borra la tarea. Con `-BorrarTodo`, además `C:\AcademIA` y las variables | Para desinstalar |
| `C:\AcademIA\ingestor\ejecutar-ingesta.bat` | Una corrida manual del ingestor | Para no esperar los 2 minutos de la vigilancia |
| `C:\AcademIA\ingestor\consultar-indice.bat "pregunta"` | Búsqueda desde la consola | Pruebas rápidas |

---

## 7. Dónde mirar si algo falla

| Qué | Log |
|---|---|
| Arranque automático | `C:\AcademIA\logs\academia-inicio.log` |
| Ingestor y API | `C:\AcademIA\datos\logs\ingesta-*.log` y `api-*.log` |
| Modelo local | `C:\AcademIA\logs\llama-server.log` (el intento anterior, por ejemplo uno fallido en la placa: `llama-server.anterior.log`) |
| Sitio (errores de PHP) | `C:\AcademIA\sitio\logs\php-errores.log` |
| Base del sitio | `C:\AcademIA\sitio\logs\mariadb.log` |

Problemas frecuentes y sus soluciones: `docs\INSTALACION-PC-NUEVA.md`, sección 7.
