import { useState, useEffect, useCallback, useRef } from 'react';
import { bridge } from '@mythetech/hermes-bridge';

export interface UseInvokeResult<TResult> {
  data: TResult | null;
  loading: boolean;
  error: Error | null;
  invoke: (...args: unknown[]) => Promise<TResult>;
  refetch: () => Promise<TResult>;
}

export interface UseInvokeOptions {
  /** Calls the method with no arguments on mount. Defaults to true; set false for methods that take arguments. */
  immediate?: boolean;
}

export function useInvoke<TResult = unknown>(method: string, options: UseInvokeOptions = {}): UseInvokeResult<TResult> {
  const immediate = options.immediate ?? true;
  const [data, setData] = useState<TResult | null>(null);
  const [loading, setLoading] = useState(immediate);
  const [error, setError] = useState<Error | null>(null);
  const mountedRef = useRef(true);
  const lastArgsRef = useRef<unknown[]>([]);

  const invoke = useCallback(async (...args: unknown[]): Promise<TResult> => {
    lastArgsRef.current = args;
    setLoading(true);
    setError(null);
    try {
      const result = await bridge.invoke<TResult>(method, ...args);
      if (mountedRef.current) {
        setData(result);
        setLoading(false);
      }
      return result;
    } catch (err) {
      const wrapped = err instanceof Error ? err : new Error(String(err));
      if (mountedRef.current) {
        setError(wrapped);
        setLoading(false);
      }
      throw wrapped;
    }
  }, [method]);

  const refetch = useCallback((): Promise<TResult> => {
    return invoke(...lastArgsRef.current);
  }, [invoke]);

  useEffect(() => {
    mountedRef.current = true;
    let cancelled = false;

    if (!immediate) {
      return () => {
        mountedRef.current = false;
      };
    }

    bridge.invoke<TResult>(method)
      .then(result => {
        if (!cancelled) {
          setData(result);
          setLoading(false);
        }
      })
      .catch(err => {
        if (!cancelled) {
          setError(err instanceof Error ? err : new Error(String(err)));
          setLoading(false);
        }
      });

    return () => {
      cancelled = true;
      mountedRef.current = false;
    };
  }, [method, immediate]);

  return { data, loading, error, invoke, refetch };
}
