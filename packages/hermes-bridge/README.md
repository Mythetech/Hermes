# @mythetech/hermes-bridge

The TypeScript bridge between the web frontend of a [Hermes](https://github.com/Mythetech/Hermes) desktop app and its .NET host. Use it with the `Mythetech.Hermes.Web` NuGet package of the same version.

```sh
npm install @mythetech/hermes-bridge
```

Register handlers and events on the host:

```csharp
var app = builder.Build();

app.Bridge.Handle("greet", (string name) => $"Hello, {name}!");
app.Bridge.On<string>("saved", path => Console.WriteLine($"Saved {path}"));

app.Run();
```

Call them from the page:

```ts
import { bridge } from '@mythetech/hermes-bridge';

const greeting = await bridge.invoke<string>('greet', 'Ada');
bridge.send('saved', '/notes/today.md');

const stop = bridge.on<number>('progress', (percent) => console.log(percent));
```

The host raises `progress` with `app.Bridge.Send("progress", 42)`. `bridge.isHermes` is false outside a Hermes window, such as in a browser tab.

## License

MIT
