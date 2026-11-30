#include <WiFi.h>
#include <PubSubClient.h>
#include <ArduinoJson.h>
#include <DHT.h>
#include <Wire.h>
#include <Adafruit_Sensor.h>
#include <Adafruit_BMP280.h>

// --- CONFIGURACIÓN DE RED Y MQTT ---
const char* ssid = "IZZI-A1B4";
const char* password = "50A5DC35A1B4";
const char* mqtt_server = "broker.hivemq.com";  // debe ser el MISMO broker que usa la app de escritorio

WiFiClient espClient;
PubSubClient client(espClient);

// --- CONFIGURACIÓN DE SENSORES ---
// 1. DHT11
#define DHTPIN 4
#define DHTTYPE DHT11
DHT dht(DHTPIN, DHTTYPE);

// 2. BMP280
#define I2C_SDA 15
#define I2C_SCL 16
Adafruit_BMP280 bmp;
bool bmpOk = false;

// 3. LDR digital (0 = noche, 1 = día)
#define LDR_PIN 5

// 4. Anemómetro de salida analógica (voltaje proporcional a la velocidad)
#define ANEMOMETRO_PIN 6      // GPIO 6 = ADC1, funciona con el WiFi activo
#define DIVISOR 2.0           // divisor con dos resistencias iguales: 3.8 V -> 1.9 V en el pin
#define V_SENSOR_MAX 3.8      // voltaje del sensor a su velocidad máxima
#define VEL_MAX_MS 30.0       // ASUMIDO: velocidad máxima del sensor en m/s. REVISA la ficha del producto
#define V_MINIMO 0.05         // por debajo de este voltaje se reporta viento 0

// Lee el voltaje del sensor (promedio de 32 muestras para reducir ruido) y lo pasa a km/h
float leerVientoKmh() {
  uint32_t suma = 0;
  for (int i = 0; i < 32; i++) {
    suma += analogReadMilliVolts(ANEMOMETRO_PIN);
    delayMicroseconds(300);
  }
  float vSensor = (suma / 32.0) / 1000.0 * DIVISOR;   // voltaje real del sensor, en volts
  if (vSensor < V_MINIMO) return 0;
  float ms = (vSensor / V_SENSOR_MAX) * VEL_MAX_MS;   // m/s
  return ms * 3.6;                                    // km/h
}

// --- Últimos valores válidos y temporizadores ---
float temperatura = 0, humedad = 0, presion = 0, viento = 0;
bool dhtListo = false;
unsigned long tViento = 0, tDht = 0, tWifi = 0, tMqtt = 0;

void setup() {
  Serial.begin(115200);

  dht.begin();
  pinMode(LDR_PIN, INPUT);

  pinMode(ANEMOMETRO_PIN, INPUT);                   // sin pull-up: es una entrada analógica
  analogSetPinAttenuation(ANEMOMETRO_PIN, ADC_11db);

  Wire.begin(I2C_SDA, I2C_SCL);
  bmpOk = bmp.begin(0x77) || bmp.begin(0x76);
  if (!bmpOk) Serial.println("No se encontró el sensor BMP280.");

  Serial.print("Conectando a WiFi...");
  WiFi.begin(ssid, password);
  while (WiFi.status() != WL_CONNECTED) {
    delay(500);
    Serial.print(".");
  }
  Serial.println("\nWiFi Conectado!");

  client.setServer(mqtt_server, 1883);
  tViento = millis();
}

// Reconexión sin bloquear el programa
void mantenerConexion() {
  if (WiFi.status() != WL_CONNECTED) {
    if (millis() - tWifi > 10000) {
      tWifi = millis();
      Serial.println("WiFi caído, reintentando...");
      WiFi.disconnect();
      WiFi.begin(ssid, password);
    }
    return;
  }

  if (!client.connected() && millis() - tMqtt > 5000) {
    tMqtt = millis();
    Serial.print("Conectando a MQTT...");
    String clientId = "ESP32Client-" + String((uint32_t)ESP.getEfuseMac(), HEX);
    if (client.connect(clientId.c_str())) {
      Serial.println("Conectado!");
    } else {
      Serial.print("Fallo, rc=");
      Serial.println(client.state());
    }
  }
}

void loop() {
  mantenerConexion();
  client.loop();

  unsigned long ahora = millis();

  // DHT11 y BMP280 cada 2 s (el DHT11 no tolera lecturas más rápidas)
  if (ahora - tDht >= 2000) {
    tDht = ahora;

    float t = dht.readTemperature();
    float h = dht.readHumidity();
    if (!isnan(t) && !isnan(h)) {
      temperatura = t;
      humedad = h;
      dhtListo = true;
    } else {
      Serial.println("Error leyendo el DHT11 (se conserva el último valor)");
    }

    if (bmpOk) {
      float p = bmp.readPressure() / 100.0F;  // Pa a hPa
      if (p > 0) presion = p;
    }
  }

  // Viento, luz y publicación cada 1 s
  if (ahora - tViento >= 1000) {
    tViento = ahora;

    viento = leerVientoKmh();
    float radiacion = (float)digitalRead(LDR_PIN);

    if (!dhtListo) return;  // aún no hay primera lectura válida del DHT11

    StaticJsonDocument<200> doc;
    doc["temperature"] = temperatura;
    doc["humidity"] = humedad;
    doc["pressure"] = presion;
    doc["windSpeed"] = viento;
    doc["solarRadiation"] = radiacion;

    char jsonBuffer[200];
    serializeJson(doc, jsonBuffer);

    Serial.print("Enviando datos: ");
    Serial.println(jsonBuffer);

    if (client.connected()) client.publish("estacion/clima/datos", jsonBuffer);
  }
}
