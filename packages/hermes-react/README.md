# @mythetech/hermes-react

A React hook for calling the .NET handlers of a [Hermes](https://github.com/Mythetech/Hermes) desktop app, built on [`@mythetech/hermes-bridge`](https://www.npmjs.com/package/@mythetech/hermes-bridge).

```sh
npm install @mythetech/hermes-react @mythetech/hermes-bridge
```

```tsx
import { useInvoke } from '@mythetech/hermes-react';

export function Greeting() {
  const { data, loading, error, invoke } = useInvoke<string>('greet');

  return (
    <button disabled={loading} onClick={() => invoke('Ada').catch(() => {})}>
      {error ? error.message : (data ?? 'Say hello')}
    </button>
  );
}
```

`useInvoke` calls the handler once with no arguments when the component mounts. `invoke(...args)` calls it with arguments, and `refetch()` repeats the last call. Both reject when the handler fails, and `error` holds that failure.

## License

MIT
