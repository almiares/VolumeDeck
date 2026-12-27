# Requisitos y estado

| Área | Entrega 1.0 | Verificación |
| --- | --- | --- |
| Windows x64 | Mezclador autónomo de .NET 10 con WPF. | Arranque local en Windows 11. Windows 10 x64 en una edición compatible con .NET 10 queda por verificar. |
| Audio | Master, volumen y silencio por aplicación, medidores, sincronización con Windows, agrupar sesiones y selección de salida monitorizada. | Suite automatizada y recuperación del mezclador HDMI tras suspensión y reconexión. El usuario confirmó sonido por VG27VQ tras reconectar el cable. |
| Interfaz | Columnas verticales, Master fijo, desplazamiento independiente, favoritos, anclados, arrastre y panel de ocultas. Temas e idiomas seleccionables. | Pruebas con mouse y validación del arrastre táctil por el usuario. |
| Preferencias | JSON, perfiles, posición, tamaño, modo de ventana, bandeja e inicio por usuario. | Pruebas de persistencia, lectura de copias y perfiles. |
| FxSound | Integración opcional con 1.2.17.0. Consulta y confirma cambios por CLI. Mantiene salida física y presets bajo el control de FxSound. | Pruebas con transporte simulado, estado real y sesión de audio en FxSound Speakers. |
| Rendimiento | Eventos de audio, muestreo de medidores acotado y medición sin inspector conectado. | Mediciones en reposo y durante Counter-Strike 2, con FPS enviados por DXGI y comparación entre ventana visible y minimizada. Se verificó que la columna del juego desaparece al cerrarlo. |
| Diagnóstico local | Avisos mediante `Trace`, con mensajes y códigos de error. | El requisito de un registro persistente propio sigue abierto. |

VolumeDeck funciona localmente con una cuenta estándar. No incorpora telemetría ni instala controladores. La validación y los procedimientos pendientes están en la [guía de pruebas](TESTING.md).
