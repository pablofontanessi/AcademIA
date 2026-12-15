<?php
/*
 * Ruteo del servidor web integrado de PHP para la copia local del sitio.
 * Solo agrega lo que hace Apache y el servidor de PHP no: abrir index.htm como pagina de inicio de una carpeta
 * (http://localhost/investigacion/ -> index.htm -> web/index.php). Todo lo demas se sirve tal cual.
 */
$ruta = urldecode(parse_url($_SERVER['REQUEST_URI'], PHP_URL_PATH));
$archivo = rtrim($_SERVER['DOCUMENT_ROOT'], '/\\') . str_replace('/', DIRECTORY_SEPARATOR, $ruta);

if (is_dir($archivo)) {
    if (substr($ruta, -1) !== '/') {
        header('Location: ' . $ruta . '/');
        return true;
    }
    foreach (array('index.php', 'index.html', 'index.htm') as $inicio) {
        if (is_file($archivo . DIRECTORY_SEPARATOR . $inicio)) {
            if ($inicio === 'index.htm') {
                header('Content-Type: text/html');
                readfile($archivo . DIRECTORY_SEPARATOR . $inicio);
                return true;
            }
            return false;
        }
    }
}
return false;
