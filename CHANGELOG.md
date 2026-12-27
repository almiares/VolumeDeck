# Historial de cambios

## 1.0.1

- Icono de VolumeDeck para el ejecutable, sus ventanas y la bandeja.
- La minimización conserva el acceso desde la barra de tareas. El menú de la bandeja ofrece una acción explícita para ocultar el mezclador.
- El mezclador se ajusta al área útil del monitor recordado al abrirse o restaurarse.
- Verificación de recuperación de HDMI VG27VQ tras suspensión con 1.0.0 y de desconexión, reconexión y sonido con 1.0.1.
- Validación de volumen, silencio, consumo, FPS y desaparición de la columna al cerrar Counter-Strike 2. [Registro de pruebas](docs/TESTING.md)

## 1.0.0

- Mezclador WPF con control de volumen, silencio y medidores para las sesiones de Windows. Master permanece fijo y el selector permite seguir la salida multimedia predeterminada o supervisar otra.
- Lista inicial de aplicaciones abiertas, iconos originales cuando están disponibles y actualización al abrir o cerrar aplicaciones.
- Organización dentro de cada columna, arrastre horizontal, favoritos, anclados y panel **Ocultas** con desplazamiento independiente.
- Preferencias y perfiles en JSON, temas claro y oscuro, español e inglés, modos de ventana, bandeja e inicio con Windows por usuario.
- Integración opcional con la CLI de FxSound 1.2.17.0 para consultar estado, seleccionar su salida física y preset, y controlar el procesamiento.
- Ejecutable autónomo para Windows x64 y scripts locales de compilación y empaquetado.
- Validación de arrastre con mouse y pantalla táctil. La recuperación física de HDMI y las pruebas durante videojuegos permanecen abiertas. [Registro de pruebas](docs/TESTING.md)
