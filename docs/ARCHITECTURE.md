# Arquitectura

| Proyecto | Responsabilidad |
| --- | --- |
| `VolumeDeck.App` | Ventanas y controles WPF, modelos de vista, catálogo de ventanas abiertas, iconos, bandeja e inicio de sesión. Compone los servicios en el arranque. |
| `VolumeDeck.Core` | Modelos y contratos independientes de Windows. Combina aplicaciones y sesiones, define el orden de las columnas y aplica perfiles. |
| `VolumeDeck.Audio.Windows` | Dispositivos, sesiones, niveles y eventos de Windows Core Audio mediante NAudio. |
| `VolumeDeck.Infrastructure` | Lectura y escritura versionada de preferencias y perfiles en JSON. |
| `VolumeDeck.Integrations.FxSound` | Transporte y validación de la CLI oficial de FxSound 1.2.17.0. Implementa el contrato opcional de Core. |
| `VolumeDeck.Tests` | Pruebas automatizadas y comprobaciones bajo demanda de Core Audio y FxSound en Windows. |

El motor implementa los contratos de dispositivos, sesiones y volumen de Core en un hilo dedicado con COM MTA. Serializa lecturas, cambios y liberación de recursos. El modelo de vista entrega los cambios al dispatcher de WPF y concilia las sesiones con el catálogo de ventanas. Las escrituras de volumen incluyen el identificador de salida esperado para evitar que un cambio en cola termine en otro dispositivo.

La salida seleccionada define el dispositivo observado. La salida predeterminada de Windows y la salida física administrada por FxSound conservan sus propios mecanismos de control. La lectura de medidores se hace a intervalos de 40 ms con el mezclador visible y se detiene cuando se oculta o minimiza.

La persistencia separa las preferencias de los perfiles. `SettingsSession` agrupa escrituras próximas y `JsonSettingsStore` conserva una copia anterior. Un perfil identifica las aplicaciones por su identidad y usa el identificador del dispositivo para decidir si corresponde aplicar Master.

Los módulos emiten avisos locales mediante `Trace`. La versión actual carece de un archivo propio de diagnóstico. El ejecutable de distribución incluye .NET y sus bibliotecas nativas. Las bibliotecas administradas mantienen la metadata necesaria para WPF.
