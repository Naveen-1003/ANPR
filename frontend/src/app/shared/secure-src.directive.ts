import { Directive, ElementRef, Input, OnChanges, OnDestroy, inject } from '@angular/core';
import { AnprApiService } from '../services/anpr-api.service';

const cache = new Map<string, string>(); // url -> blob: URL (photos never change, so they are cached for the session)

/**
 * <img [secureSrc]="capture.imageUrl"> : photos need the JWT, which an ordinary <img src> cannot send, so the
 * image is downloaded through HttpClient (interceptor adds the token) and shown from a blob URL.
 */
@Directive({ selector: 'img[secureSrc]', standalone: true })
export class SecureSrcDirective implements OnChanges, OnDestroy {
  @Input() secureSrc: string | null | undefined;
  private readonly el = inject<ElementRef<HTMLImageElement>>(ElementRef);
  private readonly api = inject(AnprApiService);
  private sub?: { unsubscribe(): void };

  ngOnChanges(): void {
    this.sub?.unsubscribe();
    const url = this.secureSrc;
    const img = this.el.nativeElement;
    if (!url) { img.removeAttribute('src'); return; }
    const hit = cache.get(url);
    if (hit) { img.src = hit; return; }
    img.removeAttribute('src');
    this.sub = this.api.getImageBlob(url).subscribe({
      next: (blob) => {
        const objectUrl = URL.createObjectURL(blob);
        cache.set(url, objectUrl);
        img.src = objectUrl;
      },
      error: () => img.removeAttribute('src'),
    });
  }

  ngOnDestroy(): void { this.sub?.unsubscribe(); }
}
