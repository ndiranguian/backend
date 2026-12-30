using Google.Cloud.Firestore;

namespace DrinkApp.Api.Data;

// Thin wrapper around Firestore: the collections and numeric id counters.
// Ids stay numbers (1, 2, 3 ...) so the website and the API contract do not change.
public class Store
{
    public FirestoreDb Db { get; }
    public Store(FirestoreDb db) => Db = db;

    public CollectionReference Users => Db.Collection("users");
    public CollectionReference Phones => Db.Collection("phones");       // phone number -> user id, keeps numbers unique
    public CollectionReference Categories => Db.Collection("categories");
    public CollectionReference Products => Db.Collection("products");
    public CollectionReference Orders => Db.Collection("orders");
    public CollectionReference VisitDays => Db.Collection("visitDays"); // one document per Nairobi day
    public CollectionReference Counters => Db.Collection("counters");
    public CollectionReference ProductImages => Db.Collection("productImages"); // one document per product photo

    public DocumentReference Product(int id) => Products.Document(id.ToString());
    public DocumentReference Order(int id) => Orders.Document(id.ToString());
    public DocumentReference Category(int id) => Categories.Document(id.ToString());
    public DocumentReference ProductImage(int id) => ProductImages.Document(id.ToString());

    // Reads the counter inside a transaction. The caller must then write { next } to CounterDoc(name).
    public async Task<int> ReadNextIdAsync(Transaction tx, string name)
    {
        var snap = await tx.GetSnapshotAsync(Counters.Document(name));
        return snap.Exists ? (int)snap.GetValue<long>("next") + 1 : 1;
    }

    public void WriteCounter(Transaction tx, string name, int next) =>
        tx.Set(Counters.Document(name), new Dictionary<string, object> { ["next"] = next });

    public Task<int> NextIdAsync(string name) => Db.RunTransactionAsync(async tx =>
    {
        var next = await ReadNextIdAsync(tx, name);
        WriteCounter(tx, name, next);
        return next;
    });
}
