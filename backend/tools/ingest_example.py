"""
Example of what the Python plate-reading service must do for every vehicle it sees.
(Uses the 'requests' package: pip install requests)

    python ingest_example.py car.jpg "TN 09 AB 5678" 93 CAM-G1-ENT-01
"""
import sys
import requests

API = "http://localhost:5080"           # the .NET server
API_KEY = "dev-ingest-key-123"          # must equal Ingest:ApiKey on the server


def send_vehicle(image_path, plate, confidence, camera_id, captured_at=None, vehicle_type=None):
    data = {"cameraId": camera_id, "plateNumber": plate or "", "confidence": confidence}
    if captured_at:   data["capturedAt"] = captured_at        # ISO 8601, e.g. "2026-12-18T10:15:00+05:30"
    if vehicle_type:  data["vehicleType"] = vehicle_type      # car / bike / auto / van / bus / lorry
    with open(image_path, "rb") as f:
        r = requests.post(f"{API}/api/v1/ingest/vehicle", headers={"X-Api-Key": API_KEY},
                          data=data, files={"image": ("vehicle.jpg", f, "image/jpeg")}, timeout=15)
    r.raise_for_status()                # 401 bad key, 404 unknown camera, 409 camera off, 400 bad image
    return r.json()                     # {eventId, outcome, recognized, plate, sessionId, message}


if __name__ == "__main__":
    path, plate, conf, cam = sys.argv[1:5]
    print(send_vehicle(path, plate, float(conf), cam))
