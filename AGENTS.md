# VolumeDeck

- Comunícate en español y utiliza inglés en identificadores y nombres de componentes.
- Mantén C#, .NET 10 LTS, WPF/MVVM, NAudio y Windows Core Audio como base. Consulta antes de cambiar la arquitectura, instalar dependencias nuevas, modificar configuraciones de Windows o publicar el repositorio.
- Conserva Core independiente de Windows y de la interfaz. Crea proyectos cuando haya funcionalidad que implementar.
- Mantén el uso normal sin permisos de administrador, conexión a internet, telemetría ni controladores propios.
- Usa interfaces documentadas para las integraciones. FxSound es opcional. Conserva los presets personalizados y deja el enrutamiento físico gestionado por FxSound bajo su control.
- Reporta pruebas automatizadas por separado de las pruebas que necesitan hardware o interacción.
