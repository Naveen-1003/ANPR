import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';

@Component({
  selector: 'app-plate-badge',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './plate-badge.component.html',
  styleUrl: './plate-badge.component.scss',
})
export class PlateBadgeComponent {
  @Input({ required: true }) plateNumber!: string;
  @Input() size: 'sm' | 'lg' = 'lg';

  get width(): number {
    return this.size === 'sm' ? 112 : 240;
  }

  get height(): number {
    return this.size === 'sm' ? 34 : 64;
  }

  get stripWidth(): number {
    return this.size === 'sm' ? 14 : 26;
  }

  get fontSize(): number {
    return this.size === 'sm' ? 12 : 22;
  }

  get indFontSize(): number {
    return this.size === 'sm' ? 7 : 10.5;
  }
}
