import json, math, re
import pandas as pd
import openpyxl
from pyproj import Transformer

GEOJSON_PATH = "Usivka3D_network_v2_with_anchor.geojson"
CSV_PATH = "Usivka3D_coordinates_v2.csv"
XLSX_PATH = "Usivka3D_coordinates_v2.xlsx"

ANCHOR_ID = "anchor_usivka_center_church"
ANCHOR_LON = 31.687820
ANCHOR_LAT = 50.521978
K = 0.40

with open(GEOJSON_PATH, "r", encoding="utf-8") as f:
    gj = json.load(f)

df_csv = pd.read_csv(CSV_PATH)
wb = openpyxl.load_workbook(XLSX_PATH, data_only=False)
wb_val = openpyxl.load_workbook(XLSX_PATH, data_only=True)

transformer = Transformer.from_crs("EPSG:4326", "EPSG:32636", always_xy=True)
E0, N0 = transformer.transform(ANCHOR_LON, ANCHOR_LAT)
print(f"Anchor UTM 36N: E0={E0:.10f}, N0={N0:.10f}")