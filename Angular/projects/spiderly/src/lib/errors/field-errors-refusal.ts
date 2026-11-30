import { HttpErrorResponse } from '@angular/common/http';

/**
 * The field errors of a 422 `validation_failed` answer, as `unauthorizedInterceptor` hands them to the
 * code that sent the request. Each key is a JSON Pointer (RFC 6901) into the request body, for example
 * `/orderedItemsSaveBodyDTO/2/itemDTO/code`.
 *
 * The sender claims each error that it shows at its field. The interceptor shows every error that is
 * not claimed in the toast, with its own message. A claim must happen in the sender's error callback:
 * the interceptor reads the claims right after it hands the error over.
 *
 * @example
 * ```ts
 * this.apiService.saveItem(saveBody).subscribe({
 *   error: (error) => {
 *     const refusal = FieldErrorsRefusal.of(error);
 *     if (refusal?.messagesAt('/itemDTO/code')) {
 *       this.codeError = refusal.messagesAt('/itemDTO/code').join(' ');
 *       refusal.claim('/itemDTO/code');
 *     }
 *   },
 * });
 * ```
 */
export class FieldErrorsRefusal {
  private readonly claimed = new Set<string>();
  private readonly labels = new Map<string, string>();

  constructor(private readonly fieldErrors: Readonly<Record<string, readonly string[]>>) {}

  /** The refusal that the interceptor attached to `error`, or null when `error` is no 422 with field errors. */
  static of(error: unknown): FieldErrorsRefusal | null {
    return error instanceof HttpErrorResponse ? (refusals.get(error) ?? null) : null;
  }

  /** @internal Only `unauthorizedInterceptor` attaches a refusal. */
  static attach(error: HttpErrorResponse, refusal: FieldErrorsRefusal): void {
    refusals.set(error, refusal);
  }

  /** Each pointer that holds an error, in the order of the answer. */
  get pointers(): string[] {
    return Object.keys(this.fieldErrors);
  }

  /** The messages at `pointer`, or undefined when it holds none. */
  messagesAt(pointer: string): readonly string[] | undefined {
    return this.fieldErrors[pointer];
  }

  /** Marks the errors at `pointer` as shown by the sender, so the toast does not show them. */
  claim(pointer: string): void {
    this.claimed.add(pointer);
  }

  /**
   * Names the field at `pointer` for a person, so its toast reads "{label}: {message}". Use it for a
   * field that the sender knows but does not show, so the person learns which field the error is about.
   */
  label(pointer: string, label: string): void {
    this.labels.set(pointer, label);
  }

  /** The toast text of each error that no one claimed, one for each message. */
  unclaimedMessages(): string[] {
    return this.pointers
      .filter((pointer) => !this.claimed.has(pointer))
      .flatMap((pointer) => {
        const label = this.labels.get(pointer);
        return this.fieldErrors[pointer].map((message) => (label ? `${label}: ${message}` : message));
      });
  }
}

const refusals = new WeakMap<HttpErrorResponse, FieldErrorsRefusal>();
