using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LegacyLab8.Store
{
    public class StoreOrderManager
    {
        private readonly List<Dictionary<string, object>> _products = new();
        private readonly List<Dictionary<string, object>> _orders = new();
        private readonly List<string> _auditLog = new();
        private int _nextProductId = 1;
        private int _nextOrderId = 1;
        private double _defaultTaxRate = 0.20;
        private string _currency = "UAH";

        public int CreateProduct(string name, double price, int stock, string category)
        {
            var (normalizedName, normalizedCategory) = ValidateAndNormalizeProduct(name, price, stock, category);

            var product = new Dictionary<string, object>
            {
                ["Id"] = _nextProductId++,
                ["Name"] = name.Trim(),
                ["Price"] = price,
                ["Stock"] = stock,
                ["Category"] = category.Trim(),
                ["Active"] = true
            };
            _products.Add(product);
            _auditLog.Add($"{DateTime.UtcNow:O} | CREATE_PRODUCT | Id={product["Id"]} | Name={product["Name"]} | Price={price}");
            return (int)product["Id"];
        }

        public Dictionary<string, object>? GetProduct(int id)
        {
            return FindActiveProduct(id);
        }

        public bool UpdateProduct(int id, string name, double price, int stock, string category)
        {
            var target = FindActiveProduct(id);
            if (target == null) return false;

            var (normalizedName, normalizedCategory) = ValidateAndNormalizeProduct(name, price, stock, category);

            target["Name"] = name.Trim();
            target["Price"] = price;
            target["Stock"] = stock;
            target["Category"] = category.Trim();

            _auditLog.Add($"{DateTime.UtcNow:O} | UPDATE_PRODUCT | Id={target["Id"]} | Name={target["Name"]} | Price={price}");
            return true;
        }

        public bool DeleteProduct(int id)
        {
            var target = FindActiveProduct(id);
            if (target == null) return false;

            target["Active"] = false;
            LogAudit("DELETE_PRODUCT", $"Id={id} | Name={target["Name"]} | Price={target["Price"]}");
            return true;
        }

        public string ProcessOrder(
            string customerName,
            string customerTier,
            List<(int ProductId, int Quantity)> items,
            string? promoCode,
            bool expressDelivery,
            bool isCorporate)
        {
            if (string.IsNullOrWhiteSpace(customerName))
                throw new ArgumentException("Customer name is required");
            if (items == null || items.Count == 0)
                throw new ArgumentException("Order must contain at least one item");

            double subtotal = 0;
            int totalUnits = 0;
            var lineSummaries = new List<string>();

            foreach (var item in items)
            {
                var found = FindActiveProduct(item.ProductId);

                if (found == null)
                    throw new InvalidOperationException($"Product {item.ProductId} not found");
                if (item.Quantity <= 0)
                    throw new ArgumentException($"Invalid quantity for product {item.ProductId}");

                int currentStock = (int)found["Stock"];
                if (currentStock < item.Quantity)
                    throw new InvalidOperationException($"Insufficient stock for product {found["Name"]}");

                double unitPrice = (double)found["Price"];
                string category = (string)found["Category"];
                double lineTotal = ApplyCategoryDiscount(unitPrice * item.Quantity, category, item.Quantity);

                found["Stock"] = currentStock - item.Quantity;
                subtotal += lineTotal;
                totalUnits += item.Quantity;
                lineSummaries.Add($"- {found["Name"]} x{item.Quantity} = {lineTotal.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            }

            double discountRate = CalculateTotalDiscountRate(subtotal, totalUnits, customerTier, promoCode);
            double discountAmount = subtotal * discountRate;
            double afterDiscount = subtotal - discountAmount;

            double deliveryFee = CalculateDeliveryFee(afterDiscount, expressDelivery);
            double taxAmount = CalculateTaxAmount(afterDiscount, deliveryFee, isCorporate);
            double grandTotal = CalculateOrderTotalWithTax(subtotal, discountAmount, deliveryFee, isCorporate);

            int orderId = _nextOrderId++;
            var orderRecord = new Dictionary<string, object>
            {
                ["Id"] = orderId,
                ["CustomerName"] = customerName.Trim(),
                ["CustomerTier"] = customerTier ?? "STANDARD",
                ["Subtotal"] = subtotal,
                ["DiscountAmount"] = discountAmount,
                ["DeliveryFee"] = deliveryFee,
                ["TaxAmount"] = taxAmount,
                ["Total"] = grandTotal,
                ["Status"] = "CONFIRMED"
            };
            _orders.Add(orderRecord);
            LogAudit("CREATE_ORDER", $"OrderId={orderId} | Total={grandTotal:F2}");

            return FormatOrderReceipt(
                    orderId,
                    customerName.Trim(),
                    customerTier,
                    lineSummaries,
                    subtotal,
                    discountAmount,
                    deliveryFee,
                    taxAmount,
                    grandTotal);
        }

        public double CalculateTotalRevenueWithTax(bool includeUnconfirmed)
        {
            double total = 0;
            foreach (var order in _orders)
            {
                string status = (string)order["Status"];
                if (!includeUnconfirmed && status != "CONFIRMED")
                    continue;

                double subtotal = (double)order["Subtotal"];
                double discountAmount = (double)order["DiscountAmount"];
                double deliveryFee = (double)order["DeliveryFee"];
                total += CalculateOrderTotalWithTax(subtotal, discountAmount, deliveryFee, isCorporate: false);
            }
            return total;
        }

        public string GenerateDailySummaryReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== DAILY STORE SUMMARY ===");
            sb.AppendLine($"Active products count: {_products.Count}");
            sb.AppendLine($"Orders count: {_orders.Count}");
            sb.AppendLine($"Audit entries: {_auditLog.Count}");
            sb.AppendLine($"Revenue (confirmed): {CalculateTotalRevenueWithTax(false).ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            return sb.ToString();
        }
        
        private (string Name, string Category) ValidateAndNormalizeProduct(string name, double price, int stock, string category)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2)
                throw new ArgumentException("Invalid product name");
            if (price <= 0 || double.IsNaN(price) || double.IsInfinity(price))
                throw new ArgumentException("Invalid product price");
            if (stock < 0)
                throw new ArgumentException("Invalid product stock");

            string normalizedCategory = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
            return (name.Trim(), normalizedCategory);
        }

        private void LogAudit(string action, string details)
        {
            _auditLog.Add($"{DateTime.UtcNow:O} | {action} | {details}");
        }

        private Dictionary<string, object>? FindActiveProduct(int id)
        {
            foreach (var p in _products)
            {
                if ((int)p["Id"] == id && (bool)p["Active"])
                    return p;
            }
            return null;
        }

        private static double ApplyCategoryDiscount(double baseAmount, string category, int quantity)
        {
            if (category.Equals("Electronics", StringComparison.OrdinalIgnoreCase) && quantity >= 3)
                return baseAmount * 0.92;
            if (category.Equals("Books", StringComparison.OrdinalIgnoreCase) && quantity >= 5)
                return baseAmount * 0.90;
            if (category.Equals("Food", StringComparison.OrdinalIgnoreCase) && quantity >= 10)
                return baseAmount * 0.95;

            return baseAmount;
        }

        private string FormatOrderReceipt(
            int orderId,
            string customerName,
            string customerTier,
            List<string> lineSummaries,
            double subtotal,
            double discountAmount,
            double deliveryFee,
            double taxAmount,
            double grandTotal)
        {
            string tierLabel = string.IsNullOrWhiteSpace(customerTier) ? "STANDARD" : customerTier;
            var sb = new StringBuilder();
            sb.AppendLine($"ORDER #{orderId} | STATUS: CONFIRMED");
            sb.AppendLine($"Customer: {customerName} ({tierLabel})");
            foreach (var line in lineSummaries)
                sb.AppendLine(line);
            sb.AppendLine($"Subtotal: {subtotal.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"Discount: -{discountAmount.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"Delivery: {deliveryFee.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"Tax: {taxAmount.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"TOTAL: {grandTotal.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            return sb.ToString();
        }
        private static double CalculateTotalDiscountRate(double subtotal, int totalUnits, string? customerTier, string? promoCode)
        {
            double rate = 0.0;

            if (!string.IsNullOrWhiteSpace(customerTier))
            {
                rate += customerTier.Trim().ToUpperInvariant() switch
                {
                    "VIP" => subtotal > 5000 ? 0.15 : 0.10,
                    "GOLD" => subtotal > 3000 ? 0.10 : 0.05,
                    "SILVER" => totalUnits >= 5 ? 0.05 : 0.02,
                    _ => 0.0
                };
            }

            if (!string.IsNullOrWhiteSpace(promoCode))
            {
                rate += promoCode.Trim().ToUpperInvariant() switch
                {
                    "SAVE10" when subtotal >= 1000 => 0.10,
                    "WELCOME5" => 0.05,
                    "BIGORDER20" when subtotal >= 10000 => 0.20,
                    _ => 0.0
                };
            }

            return Math.Min(rate, 0.35);
        }

        private static double CalculateDeliveryFee(double afterDiscount, bool expressDelivery)
        {
            if (expressDelivery)
                return afterDiscount >= 5000 ? 0.0 : 150.0;

            return afterDiscount >= 2000 ? 0.0 : 70.0;
        }

        private double CalculateTaxAmount(double afterDiscount, double deliveryFee, bool isCorporate)
        {
            double taxRate = isCorporate ? _defaultTaxRate * 0.8 : _defaultTaxRate;
            return (afterDiscount + deliveryFee) * taxRate;
        }

        private double CalculateOrderTotalWithTax(double subtotal, double discountAmount, double deliveryFee, bool isCorporate)
        {
            double afterDiscount = subtotal - discountAmount;
            double taxAmount = CalculateTaxAmount(afterDiscount, deliveryFee, isCorporate);
            return afterDiscount + deliveryFee + taxAmount;
        }
    }
}