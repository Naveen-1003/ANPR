import { Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { UnrecognizedReason, VehicleStyle } from '../../models';

@Component({
  selector: 'app-vehicle-illustration',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './vehicle-illustration.component.html',
  styleUrl: './vehicle-illustration.component.scss',
})
export class VehicleIllustrationComponent {
  @Input() vehicleStyle: VehicleStyle | string = 'sedan';
  @Input() plateText = '';
  @Input() mode: 'card' | 'camera' = 'card';
  @Input() small = false;
  @Input() distortionReason: UnrecognizedReason | null = null;

  get gradientId(): string {
    const clean = (this.plateText || this.vehicleStyle || 'veh').replace(/[^a-zA-Z0-9]/g, '');
    return `bodyGrad-${clean}-${this.mode}`;
  }

  get blurPx(): number {
    if (!this.distortionReason) return 0;
    const map: Record<UnrecognizedReason, number> = {
      'Blurred image': 3.5,
      'Low confidence': 1.6,
      Glare: 1,
      'Plate partly hidden': 1,
      'No plate found': 0.8,
    };
    return map[this.distortionReason] ?? 1.5;
  }

  get cameraBodyPath(): string {
    switch (this.vehicleStyle) {
      case 'van':
        return 'M18 82 L24 44 Q28 36 38 36 L195 36 Q206 36 208 46 L212 82 Z';
      case 'truck':
      case 'lorry':
        return 'M16 82 L22 48 Q26 40 36 40 L74 40 L74 28 L214 28 L214 82 Z';
      case 'pickup':
        return 'M16 82 L24 56 L54 56 L66 36 L132 36 L142 56 L214 56 L214 82 Z';
      default:
        return 'M16 82 L28 58 L62 38 L156 38 L192 58 L214 62 L214 82 Z';
    }
  }
}
