import { HttpErrorResponse } from '@angular/common/http';

/**
 * The field errors of a 422 `validation_failed` answer (the server's `FieldErrors`). Each key is a
 * JSON Pointer (RFC 6901) into the request body, for example `/orderedItemsSaveBodyDTO/2/itemDTO/code`.
 * `unauthorizedInterceptor` attaches them to the error that it hands to the code that sent the request.
 *
 * The sender claims each error that it shows at its field. The interceptor toasts each error that
 * is not claimed, with its own message. Claim in the error callback itself: the interceptor reads
 * the claims when that callback returns. A claim after an `await` or an async operator comes too
 * late, and the person sees that error twice.
 *
 * @example
 * ```ts
 * this.apiService.saveItem(saveBody).subscribe({
 *   error: (error) => {
 *     const fieldErrors = FieldErrors.of(error);
 *     const messages = fieldErrors?.messagesAt('/itemDTO/code');
 *     if (messages) {
 *       this.codeError = messages.join(' ');
 *       fieldErrors.claim('/itemDTO/code');
 *     }
 *   },
 * });
 * ```
 */
export class FieldErrors {
  private readonly claimed = new Set<string>();
  private readonly labels = new Map<string, string>();

  constructor(private readonly messages: Readonly<Record<string, readonly string[]>>) {}

  /** The field errors that the interceptor attached to `error`, or null when `error` is no 422 with field errors. */
  static of(error: unknown): FieldErrors | null {
    return error instanceof HttpErrorResponse ? (attached.get(error) ?? null) : null;
  }

  /** @internal Only `unauthorizedInterceptor` attaches field errors. */
  static attach(error: HttpErrorResponse, fieldErrors: FieldErrors): void {
    attached.set(error, fieldErrors);
  }

  /** Each pointer that holds an error, in the order of the answer. */
  get pointers(): string[] {
    return Object.keys(this.messages);
  }

  /** The messages at `pointer`, or undefined when it holds none. */
  messagesAt(pointer: string): readonly string[] | undefined {
    return this.messages[pointer];
  }

  /** Marks the errors at `pointer` as shown by the sender, so the toast does not show them. */
  claim(pointer: string): void {
    this.claimed.add(pointer);
  }

  /**
   * Gives the field at `pointer` a name for the person, so its toast reads "{label}: {message}".
   * Use it for a field that the sender holds but does not show.
   */
  setLabel(pointer: string, label: string): void {
    this.labels.set(pointer, label);
  }

  /** The toast text of each error that the sender did not claim, one for each message. */
  unclaimedMessages(): string[] {
    return this.pointers
      .filter((pointer) => !this.claimed.has(pointer))
      .flatMap((pointer) => {
        const label = this.labels.get(pointer);
        return this.messages[pointer].map((message) => (label ? `${label}: ${message}` : message));
      });
  }
}

const attached = new WeakMap<HttpErrorResponse, FieldErrors>();
