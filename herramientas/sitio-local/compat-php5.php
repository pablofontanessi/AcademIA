<?php
/*
 * Compatibilidad PHP 5 -> PHP 7.0 para correr el sitio del Area de Investigacion SIN modificarlo.
 * Se carga antes de cada pagina con auto_prepend_file (php.ini del sitio local).
 *
 * El sitio fue escrito para PHP 5.5 (WampServer 2.5) y usa funciones que PHP 7 elimino:
 *   - mysql_* (224 usos: connect, select_db, query, fetch_array, num_rows, error, errno) -> se implementan con mysqli.
 *   - ereg (10 usos, para fechas) -> se implementa con preg_match.
 * Ademas, la subida de PDF arma la ruta como $_SERVER['DOCUMENT_ROOT'] . "investigacion/pdf/": Apache entrega
 * DOCUMENT_ROOT con barra final y el servidor de PHP no; se agrega.
 *
 * Solo para la copia local del sitio (desarrollo y demo). No va al servidor real.
 */

if (!empty($_SERVER['DOCUMENT_ROOT']) && !preg_match('#[\\\\/]$#', $_SERVER['DOCUMENT_ROOT'])) {
    $_SERVER['DOCUMENT_ROOT'] .= '/';
}

if (!function_exists('mysql_connect')) {
    if (!defined('MYSQL_ASSOC')) {
        define('MYSQL_ASSOC', MYSQLI_ASSOC);
        define('MYSQL_NUM', MYSQLI_NUM);
        define('MYSQL_BOTH', MYSQLI_BOTH);
    }

    /** Ultima conexion abierta: mysql_* la usa cuando no se pasa el vinculo. */
    $GLOBALS['__compat_mysql'] = null;

    function __compat_mysql_vinculo($vinculo)
    {
        return $vinculo instanceof mysqli ? $vinculo : $GLOBALS['__compat_mysql'];
    }

    function mysql_connect($servidor = null, $usuario = null, $clave = null)
    {
        $host = $servidor;
        $puerto = (int)ini_get('mysqli.default_port');
        if ($servidor !== null && strpos($servidor, ':') !== false) {
            list($host, $p) = explode(':', $servidor, 2);
            $puerto = (int)$p;
        }
        $vinculo = @mysqli_connect($host, $usuario, $clave, '', $puerto);
        if (!$vinculo) {
            trigger_error('mysql_connect(): ' . mysqli_connect_error(), E_USER_WARNING);
            return false;
        }
        $GLOBALS['__compat_mysql'] = $vinculo;
        return $vinculo;
    }

    function mysql_pconnect($servidor = null, $usuario = null, $clave = null)
    {
        return mysql_connect($servidor, $usuario, $clave);
    }

    function mysql_select_db($base, $vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        return $v ? mysqli_select_db($v, $base) : false;
    }

    function mysql_query($sql, $vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        return $v ? mysqli_query($v, $sql) : false;
    }

    function mysql_fetch_array($resultado, $tipo = MYSQLI_BOTH)
    {
        if (!($resultado instanceof mysqli_result)) return false;
        $fila = mysqli_fetch_array($resultado, $tipo);
        return $fila === null ? false : $fila;
    }

    function mysql_fetch_assoc($resultado)
    {
        return mysql_fetch_array($resultado, MYSQLI_ASSOC);
    }

    function mysql_fetch_row($resultado)
    {
        return mysql_fetch_array($resultado, MYSQLI_NUM);
    }

    function mysql_num_rows($resultado)
    {
        return $resultado instanceof mysqli_result ? mysqli_num_rows($resultado) : false;
    }

    function mysql_num_fields($resultado)
    {
        return $resultado instanceof mysqli_result ? mysqli_num_fields($resultado) : false;
    }

    function mysql_result($resultado, $fila, $campo = 0)
    {
        if (!($resultado instanceof mysqli_result) || !mysqli_data_seek($resultado, $fila)) return false;
        $datos = mysqli_fetch_array($resultado, MYSQLI_BOTH);
        return isset($datos[$campo]) ? $datos[$campo] : false;
    }

    function mysql_insert_id($vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        return $v ? mysqli_insert_id($v) : false;
    }

    function mysql_affected_rows($vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        return $v ? mysqli_affected_rows($v) : -1;
    }

    function mysql_real_escape_string($texto, $vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        return $v ? mysqli_real_escape_string($v, $texto) : addslashes($texto);
    }

    function mysql_escape_string($texto)
    {
        return mysql_real_escape_string($texto);
    }

    function mysql_error($vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        return $v ? mysqli_error($v) : (string)mysqli_connect_error();
    }

    function mysql_errno($vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        return $v ? mysqli_errno($v) : (int)mysqli_connect_errno();
    }

    function mysql_free_result($resultado)
    {
        if ($resultado instanceof mysqli_result) mysqli_free_result($resultado);
        return true;
    }

    function mysql_close($vinculo = null)
    {
        $v = __compat_mysql_vinculo($vinculo);
        if ($v === $GLOBALS['__compat_mysql']) $GLOBALS['__compat_mysql'] = null;
        return $v ? mysqli_close($v) : false;
    }
}

if (!function_exists('ereg')) {
    /** ereg (POSIX) con PCRE: mismo resultado para las expresiones del sitio (fechas con grupos y rangos). */
    function __compat_patron($patron, $modificadores)
    {
        return '/' . str_replace('/', '\/', $patron) . '/' . $modificadores;
    }

    function ereg($patron, $texto, &$grupos = null)
    {
        if (!preg_match(__compat_patron($patron, ''), (string)$texto, $m)) return false;
        $grupos = $m;
        return strlen($m[0]) > 0 ? strlen($m[0]) : 1;
    }

    function eregi($patron, $texto, &$grupos = null)
    {
        if (!preg_match(__compat_patron($patron, 'i'), (string)$texto, $m)) return false;
        $grupos = $m;
        return strlen($m[0]) > 0 ? strlen($m[0]) : 1;
    }

    function ereg_replace($patron, $reemplazo, $texto)
    {
        return preg_replace(__compat_patron($patron, ''), $reemplazo, (string)$texto);
    }

    function eregi_replace($patron, $reemplazo, $texto)
    {
        return preg_replace(__compat_patron($patron, 'i'), $reemplazo, (string)$texto);
    }
}
