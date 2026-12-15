<?php
/*
 * AcademIA - chat sobre las investigaciones del Area (seccion web, menu de secciones junto a "Investigaciones").
 * La pagina llama desde el navegador a la API local de AcademIA (Fase 3), que busca en el indice y responde con el
 * modelo de lenguaje configurado (por defecto, el modelo local: no sale nada de la PC).
 * No usa la base del sitio. Compatible con PHP 5.4 o posterior.
 *
 * Por que el navegador llama directo a la API y no un PHP intermedio: el servidor de PHP de la copia local atiende un
 * pedido por vez; con un PHP intermedio, el sitio quedaria trabado mientras el modelo local responde (1 a 3 minutos).
 * La API acepta solo los origenes configurados (Api:OrigenesPermitidos). Para el servidor real conviene el PHP
 * intermedio con control de sesion: ver docs/INTEGRACION-CHAT-PHP.md.
 */
$api = getenv('ACADEMIA_API_URL');
if (!$api) { $api = 'http://localhost:5080/api'; }
header('Content-Type: text/html; charset=utf-8');
?>
<!DOCTYPE html>
<html lang="es">

<head>
  <meta charset="utf-8">
  <meta content="width=device-width, initial-scale=1.0" name="viewport">
  <title>AcademIA - Área de Investigación UCSE DAR</title>

  <link href="assets/img/logo.jpg" rel="icon">
  <link href="https://fonts.googleapis.com" rel="preconnect">
  <link href="https://fonts.gstatic.com" rel="preconnect" crossorigin>
  <link href="https://fonts.googleapis.com/css2?family=Roboto:wght@300;400;500;700&family=Poppins:wght@300;400;500;600;700&family=Raleway:wght@400;500;600;700&display=swap" rel="stylesheet">
  <link href="assets/vendor/bootstrap/css/bootstrap.min.css" rel="stylesheet">
  <link href="assets/vendor/bootstrap-icons/bootstrap-icons.css" rel="stylesheet">
  <link href="assets/vendor/aos/aos.css" rel="stylesheet">
  <link href="assets/vendor/glightbox/css/glightbox.min.css" rel="stylesheet">
  <link href="assets/vendor/swiper/swiper-bundle.min.css" rel="stylesheet">
  <link href="assets/css/main.css" rel="stylesheet">

  <style>
    #academia .chat { background: #fff; border-radius: 10px; box-shadow: 0 0 24px rgba(0, 0, 0, 0.08); }
    #mensajes { height: 52vh; overflow-y: auto; padding: 20px; }
    .msg { max-width: 92%; margin-bottom: 16px; padding: 12px 16px; border-radius: 10px; white-space: pre-wrap; line-height: 1.55; }
    .msg-usuario { background: var(--accent-color, #1977cc); color: #fff; margin-left: auto; }
    .msg-asistente { background: #f1f7fc; color: #2c4964; }
    .msg-error { background: #fdecea; color: #8a1c13; }
    .msg-espera { background: #f6f8fa; color: #5a6b7b; font-style: italic; }
    .cita { font-size: 0.75em; vertical-align: super; margin: 0 1px; text-decoration: none; font-weight: 600; }
    .fuentes { margin-top: 10px; padding-top: 8px; border-top: 1px solid #d8e3ec; font-size: 0.86em; white-space: normal; }
    .fuentes li { margin-bottom: 4px; }
    .fuente-citada { font-weight: 600; }
    .proyecto-acciones { margin-top: 8px; white-space: normal; }
    .proyecto-acciones .btn, .ejemplos .btn { margin: 0 6px 6px 0; }
    #estado { font-size: 0.9em; }
    .entrada { padding: 16px 20px; border-top: 1px solid #e5edf3; }
  </style>
</head>

<body class="index-page">

  <header id="header" class="header sticky-top">
    <!-- menu de secciones (como menu.php, con AcademIA activo) -->
    <div class="branding d-flex align-items-center">
      <div class="container position-relative d-flex align-items-center justify-content-between">
        <a href="index.php" class="logo d-flex align-items-center me-auto">
          <h1 class="sitename">UCSE DAR</h1>
        </a>
        <nav id="navmenu" class="navmenu">
          <ul>
            <li><a href="index.php">Inicio<br></a></li>
            <li><a href="index.php#presentacion">Presentacion</a></li>
            <li><a href="index.php#autoridades">Autoridades</a></li>
            <li><a href="index.php#organigrama">Organigrama</a></li>
            <li><a href="index.php#convocatoria">Convocatoria</a></li>
            <li><a href="index-investigacion.php">Investigaciones</a></li>
            <li><a href="academia.php" class="active">AcademIA</a></li>
          </ul>
          <i class="mobile-nav-toggle d-xl-none bi bi-list"></i>
        </nav>
      </div>
    </div>
  </header>

  <main class="main">
    <section id="academia" class="section light-background">
      <div class="container section-title" data-aos="fade-up">
        <h2>AcademIA</h2>
        <p>Preguntá en lenguaje natural sobre las investigaciones del Área. AcademIA busca en los informes finales y
          responde citando el proyecto y la página, con el enlace al PDF.</p>
        <p id="estado" class="text-muted mt-2">Verificando AcademIA…</p>
      </div>

      <div class="container" data-aos="fade-up" data-aos-delay="100">
        <div class="chat">
          <div id="mensajes" aria-live="polite"></div>

          <div class="entrada">
            <div class="ejemplos" id="ejemplos">
              <small class="text-muted d-block mb-1">Ejemplos:</small>
              <button type="button" class="btn btn-outline-secondary btn-sm">¿Existe alguna investigación sobre turismo rural?</button>
              <button type="button" class="btn btn-outline-secondary btn-sm">¿Hay estudios sobre ludopatía en adolescentes?</button>
              <button type="button" class="btn btn-outline-secondary btn-sm">¿Qué se investigó sobre seguridad informática?</button>
            </div>

            <div class="row g-2 mb-2">
              <div class="col-md-6">
                <select id="carrera" class="form-select form-select-sm" aria-label="Carrera">
                  <option value="">Todas las carreras</option>
                </select>
              </div>
              <div class="col-md-3">
                <input id="anioDesde" type="number" min="1990" max="2100" class="form-control form-control-sm" placeholder="Desde el año" aria-label="Desde el año">
              </div>
              <div class="col-md-3 text-md-end">
                <button id="nueva" type="button" class="btn btn-link btn-sm">Nueva conversación</button>
              </div>
            </div>

            <div class="input-group">
              <textarea id="pregunta" class="form-control" rows="2" maxlength="1000"
                placeholder="Escribí tu consulta. Enter para enviar, Shift+Enter para un salto de línea."></textarea>
              <button id="enviar" class="btn btn-primary" type="button"><i class="bi bi-send"></i> Preguntar</button>
            </div>
            <small class="text-muted">Las respuestas las genera un modelo de lenguaje a partir de los informes. Verificá
              siempre en el PDF citado.</small>
          </div>
        </div>
      </div>
    </section>
  </main>

  <a href="#" id="scroll-top" class="scroll-top d-flex align-items-center justify-content-center"><i class="bi bi-arrow-up-short"></i></a>
  <div id="preloader"></div>

  <script src="assets/vendor/bootstrap/js/bootstrap.bundle.min.js"></script>
  <script src="assets/vendor/aos/aos.js"></script>
  <script src="assets/vendor/glightbox/js/glightbox.min.js"></script>
  <script src="assets/vendor/purecounter/purecounter_vanilla.js"></script>
  <script src="assets/vendor/swiper/swiper-bundle.min.js"></script>
  <script src="assets/js/main.js"></script>

  <script>
  (function () {
    'use strict';
    var API = <?php echo json_encode($api); ?>;
    var historial = [];
    var ocupado = false;

    var $ = function (id) { return document.getElementById(id); };
    var mensajes = $('mensajes');

    function crear(etiqueta, clase, texto) {
      var e = document.createElement(etiqueta);
      if (clase) e.className = clase;
      if (texto !== undefined && texto !== null) e.textContent = texto;   // siempre como texto: nada de innerHTML
      return e;
    }

    function agregar(clase, texto) {
      var m = crear('div', 'msg ' + clase, texto);
      mensajes.appendChild(m);
      mensajes.scrollTop = mensajes.scrollHeight;
      return m;
    }

    // Texto de la respuesta con las citas [n] convertidas en enlaces al PDF, en la pagina citada.
    function textoConCitas(contenedor, texto, fuentes) {
      var partes = texto.split(/(\[\d+(?:\s*,\s*\d+)*\])/);
      partes.forEach(function (parte) {
        var m = parte.match(/^\[(\d+(?:\s*,\s*\d+)*)\]$/);
        if (!m) { contenedor.appendChild(document.createTextNode(parte)); return; }
        m[1].split(',').forEach(function (n) {
          var f = fuentes[parseInt(n, 10) - 1];
          if (!f) return;
          var a = crear('a', 'cita', '[' + f.numero + ']');
          if (f.enlace) { a.href = f.enlace; a.target = '_blank'; a.rel = 'noopener'; }
          a.title = f.tituloProyecto + (f.pagina ? ' (pág. ' + f.pagina + ')' : '');
          contenedor.appendChild(a);
        });
      });
    }

    function mostrarRespuesta(datos) {
      var m = agregar('msg-asistente');
      textoConCitas(m, datos.respuesta, datos.fuentes || []);
      if (!datos.sinEvidencia && datos.fuentes && datos.fuentes.length) {
        var bloque = crear('div', 'fuentes');
        bloque.appendChild(crear('strong', null, 'Fuentes'));
        var lista = crear('ul', 'mb-1 ps-3');
        datos.fuentes.forEach(function (f) {
          var li = crear('li', f.citada ? 'fuente-citada' : '');
          li.appendChild(document.createTextNode('[' + f.numero + '] ' + f.tituloProyecto + (f.anio ? ' (' + f.anio + ')' : '')));
          if (f.seccion) li.appendChild(document.createTextNode(' · ' + f.seccion));
          if (f.enlace) {
            li.appendChild(document.createTextNode(' · '));
            var a = crear('a', null, 'PDF, pág. ' + f.pagina);
            a.href = f.enlace; a.target = '_blank'; a.rel = 'noopener';
            li.appendChild(a);
          } else {
            li.appendChild(document.createTextNode(' · ficha del proyecto'));
          }
          lista.appendChild(li);
        });
        bloque.appendChild(lista);

        // Un boton "Resumir" por proyecto (CU-04).
        var acciones = crear('div', 'proyecto-acciones');
        var vistos = {};
        datos.fuentes.forEach(function (f) {
          if (vistos[f.idInv]) return;
          vistos[f.idInv] = true;
          var b = crear('button', 'btn btn-outline-primary btn-sm', 'Resumir proyecto ' + f.idInv);
          b.type = 'button';
          b.title = f.tituloProyecto;
          b.addEventListener('click', function () { resumir(f.idInv, f.tituloProyecto); });
          acciones.appendChild(b);
        });
        bloque.appendChild(acciones);
        m.appendChild(bloque);
      }
      mensajes.scrollTop = mensajes.scrollHeight;
    }

    // Aviso de espera con los segundos que van pasando (el modelo local tarda 1 a 3 minutos).
    function esperar(texto) {
      var m = agregar('msg-espera', texto);
      var inicio = Date.now();
      var reloj = setInterval(function () {
        m.textContent = texto + ' ' + Math.round((Date.now() - inicio) / 1000) + ' s';
      }, 1000);
      return function () { clearInterval(reloj); m.remove(); };
    }

    function bloquear(si) {
      ocupado = si;
      $('enviar').disabled = si;
      $('pregunta').disabled = si;
    }

    function llamar(metodo, ruta, cuerpo) {
      var opciones = { method: metodo, headers: {} };
      if (cuerpo) { opciones.headers['Content-Type'] = 'application/json'; opciones.body = JSON.stringify(cuerpo); }
      return fetch(API + ruta, opciones).then(function (r) {
        return r.json().catch(function () { return {}; }).then(function (datos) {
          if (!r.ok) {
            var e = new Error(datos.detail || datos.title || ('Error ' + r.status));
            e.titulo = datos.title;
            throw e;
          }
          return datos;
        });
      }, function () {
        throw new Error('No se pudo conectar con AcademIA (' + API + '). Verificá que esté iniciado.');
      });
    }

    function mostrarError(e) {
      agregar('msg-error', (e.titulo ? e.titulo + ': ' : '') + e.message);
    }

    function preguntar(texto) {
      texto = (texto || '').trim();
      if (!texto || ocupado) return;
      agregar('msg-usuario', texto);
      $('pregunta').value = '';
      bloquear(true);
      var fin = esperar('Buscando en las investigaciones y redactando la respuesta…');
      var filtros = {};
      if ($('carrera').value) filtros.carrera = $('carrera').value;
      if ($('anioDesde').value) filtros.anioDesde = parseInt($('anioDesde').value, 10);
      llamar('POST', '/chat', { pregunta: texto, historial: historial.slice(-4), filtros: filtros })
        .then(function (datos) {
          mostrarRespuesta(datos);
          historial.push({ rol: 'usuario', texto: texto }, { rol: 'asistente', texto: datos.respuesta });
        })
        .catch(mostrarError)
        .then(function () { fin(); bloquear(false); $('pregunta').focus(); });
    }

    function resumir(idInv, titulo) {
      if (ocupado) return;
      agregar('msg-usuario', 'Resumí el proyecto ' + idInv + ': ' + titulo);
      bloquear(true);
      var fin = esperar('Leyendo el informe final y armando el resumen…');
      llamar('POST', '/proyectos/' + idInv + '/resumen')
        .then(function (r) {
          var m = agregar('msg-asistente', 'Resumen de "' + r.titulo + '" (' + r.basadoEn + ')\n\n' + r.resumen);
          if (r.paginas && r.paginas.length) {
            var bloque = crear('div', 'fuentes');
            bloque.appendChild(document.createTextNode('Páginas usadas: '));
            r.paginas.forEach(function (p, i) {
              if (i) bloque.appendChild(document.createTextNode(', '));
              var a = crear('a', null, p.numero + ' (' + p.seccion + ')');
              a.href = p.enlace; a.target = '_blank'; a.rel = 'noopener';
              bloque.appendChild(a);
            });
            m.appendChild(bloque);
          }
        })
        .catch(mostrarError)
        .then(function () { fin(); bloquear(false); });
    }

    // Estado de AcademIA y carreras para el filtro.
    llamar('GET', '/estado').then(function (e) {
      var modelo = e.chat ? (e.chat.proveedor === 'local' ? 'modelo local ' : 'modelo en la nube ') + e.chat.modelo : '';
      $('estado').textContent = 'AcademIA disponible · ' + e.indice.informesIndexados + ' informes finales y ' +
        e.indice.proyectos + ' proyectos · ' + modelo +
        (e.chat && e.chat.proveedor === 'local' ? ' (las respuestas pueden tardar 1 a 3 minutos)' : '');
      $('estado').className = 'text-success';
    }).catch(function (e) {
      $('estado').textContent = e.message;
      $('estado').className = 'text-danger';
    });
    llamar('GET', '/filtros').then(function (f) {
      (f.carreras || []).forEach(function (c) {
        var o = crear('option', null, c);
        o.value = c;
        $('carrera').appendChild(o);
      });
    }).catch(function () { });

    agregar('msg-asistente', 'Hola, soy AcademIA. Puedo decirte si existe alguna investigación sobre un tema, ' +
      'contarte qué encontró y en qué informe y página está. ¿Qué querés consultar?');

    $('enviar').addEventListener('click', function () { preguntar($('pregunta').value); });
    $('pregunta').addEventListener('keydown', function (e) {
      if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); preguntar($('pregunta').value); }
    });
    $('nueva').addEventListener('click', function () {
      if (ocupado) return;
      historial = [];
      mensajes.textContent = '';
      agregar('msg-asistente', 'Empezamos una conversación nueva. ¿Qué querés consultar?');
    });
    Array.prototype.forEach.call(document.querySelectorAll('#ejemplos button'), function (b) {
      b.addEventListener('click', function () { preguntar(b.textContent); });
    });
  })();
  </script>
</body>

</html>
