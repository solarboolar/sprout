# Sprout.Windows

Real Windows implementations of the interfaces in `Sprout.Core`.

- `Sensors/`: `IMemorySensor`, `ICpuSensor`, `IBatterySensor`, `IDiskSensor`,
  `IQuietStateSensor`, `IAppUsageSource`, `IPortSource` (thread "Sensors")
- `Actions/`: `IAppActions` (thread "Actions")

Windows-only: cloud threads can build this project but not run it. Anything here
must be checked on a real Windows PC before it's called done.
