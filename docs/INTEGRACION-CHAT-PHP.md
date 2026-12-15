# Integrar el chat de AcademIA al sitio PHP (con el modelo local)

Este documento dice qué ya está hecho y qué falta para que los investigadores usen el chat **desde el sitio PHP del
área de investigación**, con el modelo de lenguaje local, es decir, sin que ningún dato salga de la PC o del servidor.
Hasta ahora no se modificó nada del sitio (`Proyecto UCSE/`): todo lo de este documento es trabajo pendiente.

---

## 1. Qué ya está resuelto

| Pieza | Estado |
|---|---|
| Índice con los 73 informes finales, actualizado solo cuando se carga uno nuevo | Hecho (Fase 1) |
| API local `http://localhost:5080`: búsqueda, proyecto, relacionados, contexto, filtros | Hecho (Fase 2) |
| `POST /api/chat` (pregunta con historial y filtros) y `POST /api/proyectos/{id}/resumen` | Hecho (Fase 3) |
| Modelo local (llama.cpp + Qwen3-4B) iniciado por la tarea programada | Hecho (Fase 3) |
| Respuestas con fuentes citadas: proyecto, sección, página y enlace al PDF en esa página | Hecho |
| "Sin evidencia" sin llamar al modelo; errores 503 claros si el modelo o la base no responden | Hecho |
| Clave de acceso opcional (`Api:Clave`, encabezado `X-Api-Key`) y CORS opcional (`Api:OrigenesPermitidos`) | Hecho, apagados por defecto |
| Página del chat dentro del sitio, control de acceso, llamada desde PHP | **Falta** (este documento) |

## 2. Arquitectura propuesta

```
 Navegador del investigador
     │  1. abre chat.php (página del sitio, con su sesión)
     ▼
 Sitio PHP (Apache + PHP 5.5, WampServer)
     │  2. chat.php envía la pregunta por fetch() a chat_api.php (mismo sitio)
     │  3. chat_api.php controla la sesión y reenvía a la API, con la clave
     ▼
 API de AcademIA  http://localhost:5080/api/chat      (no expuesta afuera de la PC)
     │  4. busca en el índice (PostgreSQL) y arma las fuentes
     ▼
 Modelo local  http://127.0.0.1:8081  (llama-server + Qwen3-4B)
     │  5. redacta la respuesta citando [n]
     ▼
 La respuesta vuelve por el mismo camino. Los enlaces abren el PDF del sitio en la página citada.
```

**Por qué conviene pasar por un PHP intermedio (proxy) y no llamar a la API desde el navegador:**
- La API y el modelo siguen escuchando solo en la PC: no hay que abrir puertos.
- La clave de la API queda en el servidor, no en el JavaScript.
- El chat queda detrás del login del sitio: solo lo usan los investigadores con usuario.
- No hace falta CORS.

## 3. Decisiones previas (antes de programar)

| # | Decisión | Opciones | Recomendación |
|---|---|---|---|
| D1 | ¿En qué parte del sitio va el chat? | (a) Administración (`admin/`, Bootstrap 3.2), (b) sección pública (`web/`, Bootstrap 5.3) con login | (a) para el piloto: ya tiene login y los usuarios son internos |
| D2 | ¿Quién puede usarlo? | Todos los usuarios de la tabla `usuarios`, o un rol nuevo | Todos los usuarios con login, porque son menos de 10 investigadores |
| D3 | ¿Dónde corren la API y el modelo? | En la misma PC que el sitio, o en otra PC de la red | Misma PC para la demo. En producción, el servidor actual (PHP 5, 2 GB) no puede correr el modelo: ver la sección 6 |
| D4 | ¿Modelo local o en la nube? | Local (privado, ~1,5 a 2 min por respuesta en CPU) o Claude (segundos, con costo) | Local para la demo, como se pidió. La API permite cambiarlo por configuración |
| D5 | ¿Se guardan las preguntas y respuestas? | No guardar / guardar para evaluar la calidad | No guardar en el piloto. Si se guardan, avisar a los usuarios |

## 4. Pasos pendientes

### Paso 1. Sitio PHP funcionando junto a AcademIA (½ día)

**Sin administrador** ya está resuelto: `herramientas\sitio-local\instalar-sitio-local.ps1` levanta una copia del sitio
con PHP 7.0 portable y su propia MariaDB (puerto 3307) en `http://localhost/investigacion/`. Ver la sección "Sitio PHP
de UCSE en local" del README. **Hecho:** `instalar-demo.ps1 -SitioLocal` conecta AcademIA a esa copia, y se probó de
punta a punta con el código del sitio: alta, subida e indexación en 47 s, y baja. Con WampServer, que requiere
administrador:

1. Instalar WampServer 2.5 y cargar el sitio y la base, como indica el README en la sección "Prueba con el sitio PHP de
   UCSE". El sitio se **copia** a `C:\wamp\www\investigacion`; el original no se toca.
2. Reinstalar AcademIA apuntando al sitio publicado. Así los enlaces de las citas son `http://localhost/investigacion/pdf/...#page=N`:
   ```powershell
   powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 `
     -RaizSitio C:\wamp\www\investigacion `
     -MySqlDelSitio "Server=localhost;Port=3306;Database=investiga;User ID=academia_lectura;Password=<clave>"
   ```
3. Comprobar que `http://localhost:5080/api/estado` responde y que en el sitio se puede iniciar sesión en
   `admin/ingreso.php`.

### Paso 2. Proteger la API con una clave (15 minutos)

1. Generar una clave al azar:
   `[Convert]::ToBase64String((1..32 | % { Get-Random -Max 256 }) -as [byte[]])`.
2. Guardarla para la API como variable de entorno del usuario que corre la tarea:
   `[Environment]::SetEnvironmentVariable('Api__Clave', '<clave>', 'User')`. Reiniciar la tarea "AcademIA".
3. Guardarla para PHP en un archivo **fuera de la carpeta publicada**, por ejemplo `C:\wamp\academia-config.php`:
   ```php
   <?php define('ACADEMIA_API', 'http://localhost:5080/api'); define('ACADEMIA_CLAVE', '<clave>');
   ```
   Apache, como servicio, no ve las variables de entorno del usuario: por eso la clave va en un archivo.

### Paso 3. Proxy en PHP: `admin/chat_api.php` (½ día)

Requisitos en WampServer 2.5:
- **Extensión `php_curl` activada:** ícono de Wamp → PHP → Extensiones de PHP → `php_curl`.
- **`Timeout` de Apache de 600 o más:** en `httpd.conf`. Una respuesta local puede tardar 2 a 3 minutos, y con varias
  preguntas en cola, más.

Ejemplo **compatible con PHP 5.4/5.5** (no probado todavía: es el punto de partida):

```php
<?php
// admin/chat_api.php - Reenvía las preguntas del chat a la API de AcademIA (solo usuarios con sesión).
session_start();
header('Content-Type: application/json; charset=utf-8');
require 'C:/wamp/academia-config.php';

if (!isset($_SESSION['autorizacion']) || $_SESSION['autorizacion'] !== 'si') {
    http_response_code(401);
    echo json_encode(array('title' => 'Sesión vencida. Volvé a ingresar.'));
    exit;
}
session_write_close();   // no bloquear otras páginas del usuario mientras se espera la respuesta

$accion = isset($_GET['accion']) ? $_GET['accion'] : 'chat';
if ($accion === 'resumen') {
    $url = ACADEMIA_API . '/proyectos/' . intval($_GET['id']) . '/resumen';
    $cuerpo = '';
} else {
    $url = ACADEMIA_API . '/chat';
    $cuerpo = file_get_contents('php://input');           // {"pregunta": ..., "historial": [...], "filtros": {...}}
    if (strlen($cuerpo) > 20000) { http_response_code(413); echo json_encode(array('title' => 'Pedido demasiado largo.')); exit; }
}

set_time_limit(660);
$ch = curl_init($url);
curl_setopt_array($ch, array(
    CURLOPT_POST           => true,
    CURLOPT_POSTFIELDS     => $cuerpo,
    CURLOPT_RETURNTRANSFER => true,
    CURLOPT_CONNECTTIMEOUT => 5,
    CURLOPT_TIMEOUT        => 600,
    CURLOPT_HTTPHEADER     => array('Content-Type: application/json; charset=utf-8', 'X-Api-Key: ' . ACADEMIA_CLAVE),
));
$respuesta = curl_exec($ch);
if ($respuesta === false) {
    http_response_code(503);
    echo json_encode(array('title' => 'AcademIA no está disponible en este momento.'));
} else {
    http_response_code(curl_getinfo($ch, CURLINFO_HTTP_CODE));
    echo $respuesta;   // JSON de la API tal cual (ya viene en UTF-8)
}
curl_close($ch);
```

### Paso 4. Página del chat: `admin/chat.php` (1 a 2 días)

Qué tiene que tener:

1. **Control de sesión al principio**, igual que el proxy. Si no hay sesión, redirigir a `ingreso.php`.
2. **`header('Content-Type: text/html; charset=utf-8')`**. Las páginas de administración no declaran codificación, y
   las respuestas tienen tildes.
3. **Interfaz con Bootstrap 3.2** (la de administración):
   - caja de texto y botón "Preguntar";
   - lista de mensajes;
   - filtros opcionales de carrera y año. Los valores salen de `GET /api/filtros` y se pueden pedir una vez desde
     `chat_api.php?accion=filtros`; para eso hay que agregar esa acción al proxy.
4. **Llamada con `fetch()`**. El jQuery del sitio es la versión *slim*, que no trae `$.ajax`.
   - **Indicador de espera visible** ("Buscando en las investigaciones… puede tardar 1 a 3 minutos") y botón
     deshabilitado mientras tanto.
   - **Historial** en un arreglo de JavaScript; se mandan los últimos 4 mensajes (`historial`).
5. **Mostrar la respuesta de forma segura.**
   - Insertar el texto con `textContent`, nunca con `innerHTML` (evita que un texto malicioso ejecute código).
   - Convertir cada `[n]` en un enlace a `fuentes[n-1].enlace` (abre el PDF en la página).
   - Debajo, listar las fuentes citadas: proyecto, sección y página.
6. **"Sin evidencia":** si `sinEvidencia` es `true`, mostrar el `respuesta` tal cual, que ya trae la sugerencia de
   reformular.
7. **Botón "Resumir"** junto a cada proyecto de las fuentes. Llama a `chat_api.php?accion=resumen&id=<idInv>` y
   muestra el resumen en un modal.
8. **Errores:** 401 → "Sesión vencida", con enlace a ingresar. 503 → el `title` del problema ("AcademIA no está
   disponible" o "Modelo de lenguaje no disponible").
9. **Enlace en el menú de administración** (`menu.php`) a `chat.php`.

Esqueleto del JavaScript:

```js
const historial = [];
async function preguntar(texto) {
  agregarMensaje('usuario', texto);
  mostrarEspera(true);
  try {
    const r = await fetch('chat_api.php', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ pregunta: texto, historial: historial.slice(-4) })
    });
    const datos = await r.json();
    if (!r.ok) { agregarError(datos.title || 'Error'); return; }
    agregarRespuesta(datos.respuesta, datos.fuentes);   // textContent + [n] -> <a href=fuentes[n-1].enlace>
    historial.push({ rol: 'usuario', texto: texto }, { rol: 'asistente', texto: datos.respuesta });
  } catch (e) {
    agregarError('No se pudo conectar con AcademIA.');
  } finally {
    mostrarEspera(false);
  }
}
```

### Paso 5. Mejoras de la API recomendadas para el uso desde el sitio (1 a 2 días)

| Mejora | Por qué | Estado |
|---|---|---|
| **Respuesta en streaming** (`POST /api/chat/stream`, con Server-Sent Events) | Con el modelo local, 1 a 2 minutos sin ver nada parece un cuelgue. Mostrando el texto a medida que se escribe, la espera se percibe mucho menor. llama.cpp y Claude permiten streaming | Pendiente |
| **Cola y aviso de espera** | `llama-server` atiende una pregunta por vez y las demás esperan. Con 10 investigadores a la vez, la última espera varios minutos. Se puede informar el lugar en la cola. Con placa NVIDIA el modelo ya atiende 2 a la vez y cada respuesta tarda segundos | Pendiente en CPU; resuelto en buena parte con placa |
| **Límite de pedidos por usuario** | Evita que una persona sature el modelo | Pendiente (en el proxy o en la API) |
| **`accion=filtros` y `accion=relacionados` en el proxy** | Para los filtros (CU-02) y "ver relacionados" (CU-05) desde la página | Pendiente |

### Paso 6. Pruebas antes de abrirlo a los investigadores (½ día)

- [ ] Sin sesión, `chat.php` y `chat_api.php` no responden (redirección o 401).
- [ ] Las 10 preguntas de `herramientas\pruebas\probar-chat.ps1` hechas desde la página dan las mismas respuestas que
      por la API.
- [ ] Los enlaces `[n]` abren el PDF correcto en la página correcta.
- [ ] Una pregunta sin respuesta en el repositorio muestra el mensaje de "no encontré".
- [ ] Con el modelo local detenido, la página muestra "Modelo de lenguaje no disponible" y no se cuelga.
- [ ] Dos usuarios preguntando a la vez: los dos reciben respuesta (el segundo tarda más).
- [ ] Tildes y eñes correctas en preguntas y respuestas.
- [ ] Un texto con `<script>` en la pregunta no se ejecuta al mostrarse.
- [ ] La sesión no se bloquea mientras se espera (otra pestaña del sitio sigue funcionando).

## 5. Observaciones de seguridad sobre el sitio actual

Las encontré al revisar el código. No son parte de AcademIA, pero afectan a un chat "solo interno":

- **Páginas sin control de sesión:** solo `ingreso.php` e `ingreso2.php` usan la sesión. Las demás páginas de
  `admin/` se pueden abrir sin iniciar sesión si se conoce la dirección. Las páginas nuevas del chat sí tienen que
  controlarla (pasos 3 y 4).
- **Contraseña en texto plano en la sesión:** `ingreso.php` guarda la contraseña del usuario en `$_SESSION["pass"]`.
- **Consultas armadas concatenando texto** (`mysql_query` con variables): permiten inyección de SQL.
- **PHP 5.5 sin soporte desde 2016.**

Conviene informarlo a quien mantiene el sitio. El chat no empeora nada de esto: solo lee el índice, por su propia API.

## 6. Paso a producción (fuera del alcance de la demo)

| Tema | Qué hace falta |
|---|---|
| Servidor | El servidor actual (PHP 5, 2 GB) no puede correr el modelo ni la búsqueda. Hace falta una PC o servidor con 16 GB, 4 núcleos o más e idealmente una placa de video, en la misma red |
| Red | Si la API corre en otra máquina: `Urls = http://0.0.0.0:5080`, regla de firewall solo para el servidor del sitio, `Api:Clave` obligatoria y, si cruza la red, HTTPS (por ejemplo con un proxy inverso) |
| Servicios | Instalar PostgreSQL, la API y `llama-server` como servicios de Windows (con administrador), en lugar de la tarea al iniciar sesión |
| MySQL | El ingestor lee el MySQL del sitio con un usuario de solo lectura (`-MySqlDelSitio`) |
| Copias de seguridad | `pg_dump` de la base `academia` y copia de `C:\AcademIA\datos` (caché de vectores y copias de los PDF) |
| Modelo | Elegir el definitivo con `probar-chat.ps1`: local (privacidad, sin costo) o Claude (calidad y velocidad, con costo) |

## 7. Esfuerzo estimado

| Paso | Estimado |
|---|---|
| 1. Sitio junto a AcademIA | ½ día |
| 2. Clave de la API | 15 min |
| 3. Proxy PHP | ½ día |
| 4. Página del chat | 1 a 2 días |
| 5. Streaming y cola (recomendado) | 1 a 2 días |
| 6. Pruebas | ½ día |
| **Total para la demo integrada** | **~3 a 5 días** |
