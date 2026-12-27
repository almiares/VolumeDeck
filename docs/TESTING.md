# Pruebas de VolumeDeck

Compila la solución antes de ejecutar estos comandos desde la raíz del repositorio.

```powershell
dotnet run --project tests/VolumeDeck.Tests --no-build
dotnet run --project tests/VolumeDeck.Tests --no-build -- --list
dotnet run --project tests/VolumeDeck.Tests --no-build -- --switch VG27VQ
dotnet run --project tests/VolumeDeck.Tests --no-build -- --master
dotnet run --project tests/VolumeDeck.Tests --no-build -- --sessions
dotnet run --project tests/VolumeDeck.Tests --no-build -- --existing-session
```

- La primera ejecución simula la pérdida de HDMI, la transición a la salida activa y la recuperación de la selección previa, además de verificar el comportamiento sin dispositivos. Es una prueba lógica reproducible sin hardware.
- `--list` consulta las salidas activas, la salida multimedia predeterminada y el maestro actual.
- `--switch` selecciona otra salida activa, verifica la conexión de su maestro y vuelve a seguir la salida predeterminada de Windows. Usa una salida distinta de la predeterminada.
- `--master` cambia temporalmente el volumen hasta tres puntos porcentuales y verifica que los cambios realizados tanto por el motor como por un cliente externo de Core Audio se publiquen en el mezclador. También verifica silencio cuando el dispositivo inicialmente está audible. Al finalizar restaura el nivel y el silencio originales. Evita ajustar el volumen durante esta prueba.
- `--sessions` abre una señal de prueba a nivel bajo y verifica la detección de la sesión, ausencia de duplicados, volumen bidireccional, silencio, medidor y desactivación al cerrar el reproductor. Windows puede conservar temporalmente una sesión inactiva hasta que expire.
- `--existing-session` inicia una sesión de audio antes del motor y verifica que aparezca en la primera consulta.

Añade un fragmento inequívoco del nombre de la salida al final de `--master` o `--sessions` para probar un dispositivo específico, por ejemplo `--sessions FxSound`. Repite con FxSound abierto y con FxSound cerrado, verificando en `--list` cuál salida es la predeterminada en cada estado. Comprueba con una aplicación habitual que el audio siga la ruta esperada y que su columna solo aparezca una vez en la salida monitorizada.

## Ejecutable autónomo 1.0.0

- **Automatizado:** restauración en modo bloqueado, compilación Release y suite completadas. Se verificó el encabezado PE x64 y que la suma SHA-256 del ejecutable coincida con la copia incluida en el ZIP.
- **Arranque local:** comprobado en Windows 11 26H2 x64, compilación 26300.10253. Se abrió `VolumeDeck.exe` desde una carpeta con ese único archivo. La traza del host identificó el archivo único y la carga de WPF desde los recursos extraídos del paquete. El mezclador mostró Master y las sesiones disponibles.
- **Compatibilidad por validar:** arranque del paquete en un equipo con Windows 10 x64 compatible con .NET 10.

## HDMI físico tras suspensión

**Resultado físico:** aprobado en Windows 11 con el ejecutable autónomo 1.0.0 y la salida **VG27VQ (NVIDIA High Definition Audio)**. El observador recibió suspensión y reanudación y confirmó la salida, Master y la asociación del medidor. En la ventana del ejecutable, HDMI siguió seleccionado y Master volvió disponible. Esta prueba verificó la supervisión de HDMI. La reproducción audible por HDMI y la desconexión física se comprueban por separado.

Desde una consola local, ejecuta el comando con un nombre que identifique la salida HDMI, por ejemplo `VG27VQ`:

```powershell
dotnet run --project tests/VolumeDeck.Tests --no-build -- --hdmi VG27VQ
```

Cuando la consola lo indique, suspende Windows y reanúdalo. La prueba tiene un límite de cinco minutos y exige recibir ambos eventos de energía de Windows. Comprueba que el motor mantenga la preferencia HDMI y vuelva a ofrecer su maestro y medidor. El comando supervisa HDMI dentro del mezclador. La ruta efectiva de reproducción se verifica aparte con una aplicación que ya use esa salida. Si Windows conserva visible HDMI durante todo el ciclo, la prueba cubre la conservación del control. Una desconexión y reconexión física adicional permite comprobar también la transición a otra salida y el regreso a HDMI.

### Desconexión, reconexión y sonido

Con el ejecutable autónomo abierto y VG27VQ seleccionado en el mezclador, ejecuta estas pruebas complementarias. Elige el nombre de tu propia salida si difiere.

```powershell
dotnet run --project tests/VolumeDeck.Tests --no-build -- --hdmi-reconnect VG27VQ
dotnet run --project tests/VolumeDeck.Tests --no-build -- --hdmi-tone VG27VQ
```

En la primera prueba, desconecta al ver `READY` y reconecta cuando aparezca `UNPLUGGED`. Comprueba en el ejecutable que cambie la salida supervisada y que vuelva a HDMI. Al terminar, el segundo comando reproduce seis segundos de un tono de prueba a nivel bajo dirigido al HDMI y comprueba el pico del medidor. La confirmación audible se registra aparte, desde el monitor o los altavoces conectados a él. Ambos comandos conservan la salida predeterminada de Windows.

**Resultado físico en 1.0.1:** al desconectar el ASUS VG27VQ, el ejecutable marcó HDMI como desconectado y pasó temporalmente a FxSound Speakers. Al reconectar el cable, volvió automáticamente a VG27VQ y recuperó Master. Core Audio registró picos de **4,2 %** y **3,1 %** en los dos tonos enviados directamente al HDMI. El usuario confirmó que oyó los dos por el ASUS. Después se restauró la selección **Predeterminada de Windows** en VolumeDeck.

## Interfaz WPF

```powershell
dotnet run --project src/VolumeDeck.App --no-build
```

1. Abre una aplicación silenciosa y otra que reproduzca audio antes de iniciar VolumeDeck. Comprueba que aparezcan ambas desde el comienzo. El canal silencioso queda deshabilitado hasta que tenga una sesión en la salida seleccionada. Abre y cierra otra aplicación con el mezclador visible y verifica que su canal aparezca y desaparezca. Un canal anclado permanece visible y deshabilitado al cerrar la aplicación.
2. Reduce el ancho de la ventana hasta ocultar parte de los canales. Desplázalos con la rueda, la barra horizontal y los botones. Master debe permanecer fijo y alineado. Navega con `Tab` hasta un canal fuera del área visible y comprueba que se desplace a la vista.
3. Verifica un cambio de volumen por arrastre, otro por teclado y un cambio externo desde el mezclador de Windows. Prueba también el silencio individual. Devuelve los ajustes a sus valores iniciales.
4. En una pantalla multitáctil, mueve dos faders con dos dedos y después levanta uno mientras sigues moviendo el otro. Comprueba los porcentajes independientes. Arrastra el agarre de seis puntos de un canal con un dedo y verifica que se reordene sin cambiar su volumen.
5. Mueve la ventana entre monitores con escalas distintas y comprueba que los controles sigan alineados y accesibles al reducir la altura.
6. Abre **⋯** en una columna y selecciona **Ocultar**. Pulsa la pestaña vertical **Ocultas** y comprueba que se abra un panel dentro de la ventana, con la columna completa. Usa **⋯ → Mostrar canal** para devolverla al mezclador. En **Preferencias → Apariencia**, activa **Mostrar solo canales con sesión de audio**, guarda y confirma que filtre los canales sin sesión. Reabre VolumeDeck para comprobar que el filtro y los canales ocultos se conserven.
7. Con **Ocultas** abierto, comprueba que cada barra desplace solo sus propias columnas. Abre el panel con una columna y después con varias para comprobar cómo se ajusta el ancho.
8. Reordena dos columnas del mismo grupo arrastrando el agarre con el mouse. Verifica que la vista previa siga el puntero y la línea marque el hueco antes de soltar. Comprueba el cambio también con **⋯ → Mover a la izquierda/derecha** mediante teclado y verifica el orden al reiniciar.
9. Abre y cierra **Preferencias** con el mouse y comprueba que el botón recupere su aspecto habitual. Navega hasta el botón con `Tab` para comprobar que el foco de teclado siga indicado.

El usuario confirmó el arrastre táctil de columnas y había validado el control simultáneo de dos faders en una compilación anterior.

## Rendimiento y estabilidad del mezclador

En una instancia Debug con preferencias aisladas se usaron 30 columnas ancladas en el mezclador y otras 30 en **Ocultas**, además de las sesiones de Windows. La prueba mantuvo la ventana en primer plano y midió el mismo proceso antes y después de desconectar el inspector del escritorio.

| Escenario | CPU equivalente a un núcleo | Memoria privada |
| --- | ---: | ---: |
| **Ocultas** cerrado, inspector conectado | 99,95 % | 129,0 MiB |
| **Ocultas** cerrado, inspector desconectado | 1,55 % | 130,6 MiB |
| **Ocultas** abierto, inspector desconectado | 0,47 % | 131,2 MiB |

El inspector automatizado generó ráfagas de consultas de accesibilidad `WM_GETOBJECT`. Las pilas del proceso mostraron consultas de Windows UI Automation en el hilo de la interfaz. Al desconectar el inspector, bajaron esas consultas y la CPU del mismo proceso. Esta comparación corrige las cifras iniciales de la Etapa 5, que se habían tomado con la inspección activa.

La compilación Release con las preferencias habituales registró **0,93 % de un núcleo** durante diez segundos en primer plano con el inspector desconectado.

Para repetir la prueba, abre una sola instancia, prepara el panel que quieras medir, desconecta la inspección de la interfaz y deja el mezclador en primer plano. Ejecuta la toma de muestras desde otra sesión de terminal o inicia el comando antes de devolver el foco al mezclador. El 100 % equivale a un núcleo lógico.

```powershell
$mixer = Get-Process VolumeDeck,VolumeDeck.App -ErrorAction SilentlyContinue
$initialCpu = $mixer.TotalProcessorTime.TotalSeconds
$interval = [System.Diagnostics.Stopwatch]::StartNew()
Start-Sleep -Seconds 10
$mixer.Refresh()
[pscustomobject]@{
    CpuOneCorePercent = [math]::Round(100 * ($mixer.TotalProcessorTime.TotalSeconds - $initialCpu) / $interval.Elapsed.TotalSeconds, 2)
    PrivateMemoryMiB = [math]::Round($mixer.PrivateMemorySize64 / 1MB, 1)
}
```

## Pruebas pendientes de hardware y videojuegos

| Prueba | Estado | Criterio de aceptación |
| --- | --- | --- |
| HDMI físico tras suspensión | Aprobado para el mezclador | Se recuperaron la salida preferida, Master y la asociación del medidor. El sonido se comprobó después en la prueba de reconexión. |
| Desconexión, reconexión y reproducción audible por HDMI | Aprobado en 1.0.1 | Se observó la transición a FxSound Speakers y el regreso a VG27VQ con Master. El usuario oyó ambos tonos por el ASUS después de reconectarlo. |
| Videojuegos | Verificado en Counter-Strike 2 | Se verificaron el volumen, el silencio, la reactivación, el consumo del mezclador, los fotogramas enviados y la desaparición de la columna al cerrar el juego. |

Para probar durante un videojuego, usa una escena reproducible y registra el título, el modo de pantalla, la compilación de Windows, la salida y el estado de FxSound. Mide el consumo de VolumeDeck con la ventana visible y minimizada, con el inspector de escritorio desconectado. Repite con **Ocultas** abierto y cambia el volumen de la sesión del juego antes de devolverlo a su valor inicial. Registra interrupciones de audio, fallos de control o cierres inesperados.

### Counter-Strike 2 con VolumeDeck 1.0.1

Práctica con bots en Windows 11, con la salida predeterminada **FxSound Speakers**. VolumeDeck estaba en la tablet spacedesk y **Ocultas** permaneció abierto durante las muestras. Las cifras corresponden al proceso de VolumeDeck con el inspector desconectado.

| Escenario | Duración | CPU equivalente a un núcleo lógico | Memoria privada |
| --- | ---: | ---: | ---: |
| Antes de abrir el juego | 10 s | 2,34 % | 219,4 MiB |
| Counter-Strike en primer plano, VolumeDeck visible | 15 s | 3,74 % | 219,5 MiB |
| Counter-Strike en primer plano, VolumeDeck minimizado | 12 s | 0,00 % en la muestra | 219,2 MiB |

Core Audio mostró una sesión activa de `cs2`. La lectura `--inspect-app cs2` confirmó el ajuste desde el ejecutable del 100 % al 61 %, el silencio individual y el restablecimiento al 100 % con el sonido activado. El usuario confirmó que el sonido bajó, que el juego quedó en silencio y que el audio regresó tras reactivarlo.

#### FPS de Counter-Strike 2

Se tomaron tres muestras consecutivas en el orden visible, minimizado y visible, en la misma práctica y con Counter-Strike en primer plano. Se contaron los eventos de presentación de la única cadena DXGI de `cs2`. Esta medida refleja los fotogramas enviados por el juego. Los fotogramas que llegaron al panel se miden por separado. [Documentación de DXGI](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/ns-dxgi-dxgi_frame_statistics)

| VolumeDeck | Duración | FPS enviados |
| --- | ---: | ---: |
| Visible, primera muestra | 12,171 s | 156,03 |
| Minimizado | 12,155 s | 155,17 |
| Visible, segunda muestra | 12,163 s | 145,11 |

La muestra minimizada quedó entre las dos visibles. La variación entre las muestras visibles fue mayor que la diferencia entre minimizado y visible en la primera comparación. La serie no permite atribuir esa variación a VolumeDeck.

En una segunda apertura de Counter-Strike, se observó el fader de `cs2` en el ejecutable autónomo 1.0.1. Al cerrar el juego por completo, se verificó que el proceso del juego terminó, su columna desapareció y Master siguió disponible en la misma instancia de VolumeDeck.

## Preferencias y perfiles

La ejecución sin argumentos comprueba también la ida y vuelta de JSON, la recuperación desde la copia anterior, la protección de archivos creados por una versión más reciente y la aplicación de perfiles con sesiones y dispositivos distintos.

En la interfaz, cambia a inglés y al tema claro, modifica el ancho de canales y reinicia VolumeDeck. Comprueba que se conserven las preferencias y la posición. Marca una aplicación como favorita y ancla otra. Cierra la aplicación anclada y verifica que su canal siga visible con los controles deshabilitados. Ordena los canales dentro de un grupo y vuelve a abrir VolumeDeck para verificar el orden.

Crea un perfil, edita su nombre y sus niveles, y aplícalo. Para comprobar un canal no disponible, cierra esa aplicación antes de aplicar el perfil. Para comprobar Master, cambia a otra salida monitorizada y verifica que el perfil solo ajuste las sesiones disponibles.

Prueba minimizar y recuperar la ventana desde la barra de tareas con **Mostrar icono en la bandeja** activado. Usa **Ocultar en la bandeja** y **Mostrar mezclador** para probar esa ruta por separado. Comprueba también el comportamiento seleccionado al cerrar. Para verificar el inicio con Windows, usa una cuenta de prueba, activa la opción, cierra sesión y vuelve a entrar. Desactívala al terminar si la cuenta no debe conservar ese inicio automático.

En la tablet spacedesk, abre VolumeDeck después de guardar su posición en esa pantalla. Verifica que el encabezado, el pie y el borde **Ocultas** queden visibles. La pantalla de prueba tiene **1340 × 800 píxeles físicos** al **125 %** de escala, con un área útil de **1340 × 740 píxeles físicos**, equivalente a **1072 × 592** unidades lógicas.

**Resultado en 1.0.1:** el ejecutable autónomo abrió en el monitor spacedesk guardado con la ventana completa dentro del área útil. Una instancia con geometría inicial más grande también se ajustó al área. La prueba de minimización nativa confirmó que la ventana seguía presentándose como minimizada y volvía a mostrarse al restaurar, con el icono de bandeja configurado.

## Integración con FxSound

Las pruebas automatizadas verifican la lectura de estado, los comandos tipados, la selección de presets personalizados y las respuestas cuando falta FxSound, la versión difiere o el preset activo tiene cambios. El transporte simulado permite probar los comandos sin enviar cambios a FxSound.

Con FxSound 1.2.17.0 abierto, el siguiente comando verifica una respuesta nueva de la CLI y resume el estado:

```powershell
dotnet run --project tests/VolumeDeck.Tests --no-build -- --fx-status
```

Para una prueba manual, abre el panel **FxSound** en VolumeDeck y cambia primero un ajuste en la ventana de FxSound. Comprueba que el nuevo estado aparezca en el panel. Con un preset activo sin cambios, prueba una salida y un preset que puedas cambiar y restablecer. Prueba también apagar y encender el procesamiento. Confirma la ruta audible por separado y devuelve tus selecciones a sus valores iniciales. Al cerrar FxSound, el panel debe indicar que está cerrado y el mezclador debe seguir disponible.
