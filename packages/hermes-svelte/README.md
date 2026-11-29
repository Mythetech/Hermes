# @mythetech/hermes-svelte

Svelte stores for the .NET host of a [Hermes](https://github.com/Mythetech/Hermes) desktop app, built on [`@mythetech/hermes-bridge`](https://www.npmjs.com/package/@mythetech/hermes-bridge). The package ships its TypeScript sources.

```sh
npm install @mythetech/hermes-svelte @mythetech/hermes-bridge
```

```svelte
<script lang="ts">
  import { createInvokeStore, createEventStore } from '@mythetech/hermes-svelte';

  const runtime = createInvokeStore<string>('getRuntime');
  const progress = createEventStore<number>('progress', 0);
</script>

{#if $runtime.loading}
  <p>Loading</p>
{:else if $runtime.error}
  <p>{$runtime.error.message}</p>
{:else}
  <p>{$runtime.data}</p>
{/if}

<progress value={$progress} max="100"></progress>
```

`createInvokeStore` calls the handler when the store gets its first subscriber, and `createEventStore` holds the latest value the host sent with `app.Bridge.Send`. `hermesConnected` is false outside a Hermes window.

## License

MIT
