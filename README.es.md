<img src="docs/icon.png" width="72" alt="">

# Snipshot Clipboard

[English](README.md) · [Deutsch](README.de.md) · **Español**

**Historial del portapapeles para [Snipshot](https://github.com/dominikca32-maker/snipshot): pulsa `Win` + `V` y elige lo que copiaste antes.**

![La ventana del historial](docs/history.es.png)

- **Textos, imágenes y archivos.** Las últimas 300 entradas, hasta 60 de ellas imágenes. Se conserva el formato; `Mayús` + `Enter` pega solo el texto.
- **Búsqueda.** Empieza a escribir.
- **Fragmentos.** Guarda con nombre propio los textos que usas a menudo.
- **Se queda en tu PC.** El historial está cifrado con tu cuenta de Windows. El complemento nunca se conecta a internet. Los fragmentos son un archivo de texto legible, así que no guardes contraseñas en ellos.
- **Omite lo secreto.** No se guarda lo que los gestores de contraseñas marcan como confidencial.
- **Español, inglés y alemán**, con los colores de tu tema de Snipshot.

Mientras Snipshot está abierto, `Win` + `V` abre este historial en lugar del de Windows. Puedes elegir otra tecla en la configuración inicial o en los ajustes.

## Cómo obtenerlo

Descarga [Snipshot 1.3.0 o posterior](https://github.com/dominikca32-maker/snipshot/releases/latest). En la configuración inicial, **Historial del portapapeles** ya está marcado y Snipshot lo descarga por ti al pulsar **Descargar y seguir**. Más tarde lo encuentras en los ajustes, en **Extras**.

## Teclas

| Tecla | Qué hace |
| --- | --- |
| `Enter` o clic | Pegar |
| `Mayús` + `Enter` | Pegar sin formato |
| `Ctrl` + `1` a `9` | Pegar esa fila |
| `Ctrl` + `C` | Solo copiar |
| `Ctrl` + `B` | Guardar como fragmento |
| `Ctrl` + `N`, `F2` | Fragmento nuevo, editar fragmento |
| `Tab` | Cambiar entre historial y fragmentos |
| `Supr` | Eliminar la entrada |
| `Esc` | Vaciar la búsqueda y después cerrar |

## Compilar

Con el compilador de C# incluido en Windows, sin instalar nada:

```powershell
.\build.ps1 -Snipshot C:\Tools\Snipshot\Snipshot.exe
```

Copia `Clipboard.dll` en la carpeta `Addons` junto a `Snipshot.exe` y reinicia Snipshot.

## Licencia

[MIT](LICENSE)
