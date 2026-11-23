#include <WiFi.h>
#include <PubSubClient.h>
#include <ArduinoJson.h>
#include <DHT.h>
#include <Wire.h>
#include <Adafruit_Sensor.h>
#include <Adafruit_BMP280.h>

// --- CONFIGURACIÓN DE RED Y MQTT ---
const char* ssid = "TU WIFI";       
const char* password = "CONTRASEÑA WF"; 
const char* mqtt_server = "broker.hivemq.com";

WiFiClient espClient;
PubSubClient client(espClient);

// --- CONFIGURACIÓN DE SENSORES ---
// 1. DHT11
#define DHTPIN 4      // Cable de señal al pin 4
#define DHTTYPE DHT11
DHT dht(DHTPIN, DHTTYPE);

// 2. BMP280 
#define I2C_SDA 15    // Cable SDA al pin 15
#define I2C_SCL 16    // Cable SCL al pin 16
Adafruit_BMP280 bmp;

// 3. LDR (Fotorresistencia única - Sensor Digital)
#define LDR_PIN 5     // Cable DO al pin 5

void setup() {
  Serial.begin(115200);

  // Iniciar Sensores
  dht.begin();
  
  // Configurar el pin del LDR como entrada digital
  pinMode(LDR_PIN, INPUT);

  // Le decimos al ESP32 por cuáles pines hablará con el BMP280
  Wire.begin(I2C_SDA, I2C_SCL); 
  if (!bmp.begin(0x77)) { // 0x76 o 0x77 son las direcciones comunes del BMP280
    Serial.println("No se encontró el sensor BMP280.");
  }

  // Conectar a WiFi
  Serial.print("Conectando a WiFi...");
  WiFi.begin(ssid, password);
  while (WiFi.status() != WL_CONNECTED) {
    delay(500);
    Serial.print(".");
  }
  Serial.println("\nWiFi Conectado!");

  // Configurar MQTT
  client.setServer(mqtt_server, 1883);
}

void reconnect() {
  while (!client.connected()) {
    Serial.print("Conectando a MQTT...");
    // Intentar conectar con un ID aleatorio
    String clientId = "ESP32Client-" + String(random(0, 1000));
    if (client.connect(clientId.c_str())) {
      Serial.println("Conectado!");
    } else {
      Serial.print("Fallo, rc=");
      Serial.print(client.state());
      delay(5000);
    }
  }
}

void loop() {
  if (!client.connected()) {
    reconnect();
  }
  client.loop();

  // 1. Leer Sensores
  float t = dht.readTemperature();
  float h = dht.readHumidity();
  float p = bmp.readPressure() / 100.0F; // Convertir de Pa a hPa
  
  // Leer el único LDR (Dará 0 para noche, 1 para día)
  int estadoLuz = digitalRead(LDR_PIN);
  float radiacion = (float)estadoLuz; 

  // Viento (Simulado por ahora, ya que no tienes anemómetro conectado)
  float viento = 15.0;

  // Validar que el DHT no de error (NaN)
  if (isnan(t) || isnan(h)) {
    Serial.println("Error leyendo el DHT11");
    delay(2000);
    return;
  }

  // 2. Crear el JSON
  StaticJsonDocument<200> doc;
  doc["temperature"] = t;
  doc["humidity"] = h;
  doc["pressure"] = p;
  doc["windSpeed"] = viento;
  doc["solarRadiation"] = radiacion;

  char jsonBuffer[512];
  serializeJson(doc, jsonBuffer);

  // 3. Enviar por MQTT y mostrar en consola
  Serial.print("Enviando datos: ");
  Serial.println(jsonBuffer);
  
  client.publish("estacion/clima/datos", jsonBuffer);

  // Esperar 5 segundos antes de mandar el siguiente dato
  delay(5000);
}