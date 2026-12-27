# VolumeDeck

VolumeDeck es un mezclador de volumen por aplicación para Windows x64. Usa WPF, .NET 10 y Windows Core Audio. La interfaz está disponible en español e inglés.

## Instalar y abrir

1. Descarga [VolumeDeck-1.0.1-win-x64.zip](https://github.com/almiares/VolumeDeck/releases/download/v1.0.1/VolumeDeck-1.0.1-win-x64.zip) y extráelo en una carpeta de tu elección.
2. Abre `VolumeDeck.exe` desde esa carpeta. El ejecutable incluye el entorno de .NET Desktop y funciona con una cuenta estándar.
3. Para iniciar con Windows, activa **Preferencias → Inicio → Iniciar con Windows** después de ubicar el ejecutable en su carpeta definitiva. Si lo mueves, vuelve a configurar esa opción.

El destino es Windows 11 x64 y las ediciones de Windows 10 x64 con soporte vigente de .NET 10. La prueba del paquete de esta entrega se realizó en Windows 11. [Compatibilidad de .NET en Windows](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions)

## Usar el mezclador

El selector superior elige qué salida supervisa VolumeDeck. Master controla ese dispositivo. Para redirigir la reproducción, utiliza Windows o el panel **FxSound** cuando ese programa gestione la salida física.

El mezclador muestra las aplicaciones con ventanas abiertas y las sesiones de audio. Si una aplicación abierta aún no tiene sesión en la salida seleccionada, muestra **Sin sesión de audio** con los controles deshabilitados. Al cerrar una aplicación, su canal desaparece salvo que esté anclado o siga reproduciendo audio en segundo plano.

- Master permanece fijo a la izquierda. Desplaza las columnas con la rueda, los botones de navegación o un gesto horizontal sobre el nombre o el margen de los canales.
- Arrastra o toca un fader para cambiar el volumen. En pantallas multitáctiles, cada fader puede seguir un dedo distinto. Con teclado, `Tab` cambia de control, las flechas ajustan un punto, `Re Pág` y `Av Pág` ajustan diez, e `Inicio` y `Fin` llevan a los extremos. `Espacio` acciona el botón de silencio cuando tiene el foco.
- **Preferencias** guarda tema, idioma, ancho de canales, modo, monitor y posición de la ventana. Al abrir el mezclador se ajusta al área útil del monitor recordado. Con `F11` puedes alternar pantalla completa y con `Esc` salir de ella.
- Al minimizar desde la barra de tareas, puedes volver a abrir VolumeDeck desde la misma barra. En la bandeja puedes usar **Ocultar en la bandeja**. **Preferencias → Ventana y bandeja** permite mostrar el icono y decidir qué ocurre al cerrar la ventana.
- Abre **⋯** en una columna para marcarla como favorita, anclarla, ocultarla o moverla. También puedes arrastrar el agarre de seis puntos con el mouse o un dedo. Los anclados se reordenan entre sí.
- La pestaña vertical **Ocultas** abre las columnas ocultas dentro del mezclador. Cada panel se desplaza por separado. Usa **⋯ → Mostrar canal** para devolver una columna a su posición. En **Preferencias → Apariencia**, **Mostrar solo canales con sesión de audio** filtra la vista según la salida seleccionada. VolumeDeck guarda el orden y el filtro.
- **Perfiles de volumen** captura, edita, aplica y elimina niveles y silencios. Se aplican a las sesiones disponibles y Master solo se ajusta al coincidir la salida guardada. Los presets de ecualización se administran en FxSound.
- **FxSound** ofrece controles opcionales para la salida, el preset y el procesamiento de FxSound 1.2.17.0. [Integración con FxSound](docs/FXSOUND.md)

La configuración se guarda en `%LOCALAPPDATA%\VolumeDeck\settings.json`. El reemplazo del archivo conserva una copia anterior en `settings.json.bak`. Restablecer preferencias conserva los perfiles de volumen. Para retirar la aplicación, desactiva el inicio con Windows si lo habías activado, cierra VolumeDeck y elimina la carpeta donde lo extrajiste. Las preferencias permanecen en el perfil de usuario para una instalación futura.

## Compilar y empaquetar

Con PowerShell y el SDK x64 indicado en `global.json`, ejecuta desde la raíz:

```powershell
.\scripts\Build.ps1
.\scripts\Publish.ps1
```

El primer script restaura, compila y ejecuta las pruebas automatizadas. El segundo restaura los componentes de Windows x64 y genera el ejecutable, el ZIP, las licencias y `SHA256SUMS.txt` bajo `artifacts/`. La primera restauración utiliza NuGet. El ejecutable funciona sin conexión.

Puedes verificar la copia con `Get-FileHash .\VolumeDeck.exe -Algorithm SHA256` y comparar el resultado con `SHA256SUMS.txt`. [Empaquetado autónomo de .NET](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)

- [Arquitectura](docs/ARCHITECTURE.md)
- [Requisitos y estado de verificación](docs/REQUIREMENTS.md)
- [Pruebas](docs/TESTING.md)
- [Roadmap](docs/ROADMAP.md)
- [Historial de cambios](CHANGELOG.md)
- [Licencia MIT](LICENSE) y [avisos de terceros](docs/THIRD-PARTY-NOTICES.md)
